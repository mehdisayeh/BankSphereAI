using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BankSphere.ServiceDefaults;

public static partial class BankingMutations
{
    private const string KeyHeader = "Idempotency-Key";
    private const string ReconcileHeader = "Idempotency-Reconcile";

    public static RouteHandlerBuilder ReconcileBankingMutation<TCommand>(this RouteHandlerBuilder endpoint,
        Func<TCommand, Guid>? parent = null, Func<HttpContext, Guid, Task<bool>>? canRead = null,
        Func<IResult, bool>? responseRequiresRead = null)
        where TCommand : class =>
        endpoint.AddEndpointFilter(async (invocation, next) =>
        {
            // The enclosing resource filter and endpoint authorization run before this filter.
            var http = invocation.HttpContext;
            var headers = http.Request.Headers;
            var reconcile = headers.ContainsKey(ReconcileHeader);
            Guard.Against(reconcile && (headers[ReconcileHeader].Count != 1 || headers[ReconcileHeader][0] != "true"),
                "idempotency.reconcile", "Idempotency-Reconcile must be true.");
            if (!headers.TryGetValue(KeyHeader, out var keys) && !reconcile)
                return await next(invocation);

            var key = keys.ToString();
            Guard.Against(keys.Count != 1 || key.Length is < 16 or > 128
                || key.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.')),
                "idempotency.key", "Supply a key of 16 to 128 URL-safe characters.");
            var user = http.User;
            var subject = user.FindFirstValue("sub");
            Guard.Against(string.IsNullOrWhiteSpace(subject), "idempotency.subject", "An authenticated subject is required.", FailureKind.Forbidden);
            var tenant = user.HasClaim(EnterpriseAccess.VerifiedIdentity, "human") ? user.FindFirstValue("tid") : null;
            var route = (RouteEndpoint)http.GetEndpoint()!;
            var command = invocation.Arguments.OfType<TCommand>().Single();
            var resource = parent?.Invoke(command) ?? (Guid.TryParse(http.Request.RouteValues["id"]?.ToString(), out var id) ? id : Guid.Empty);
            var scope = Digest(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Tenant = tenant, Subject = subject, http.Request.Method, Operation = route.RoutePattern.RawText, Resource = resource, Key = key
            }));
            var services = http.RequestServices;
            var json = services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
            var fingerprint = Digest(JsonSerializer.SerializeToUtf8Bytes(command, json));
            var store = services.GetRequiredService<IMutationOutcomeStore>();
            var clock = services.GetRequiredService<TimeProvider>();
            var ct = http.RequestAborted;
            await using var transaction = await store.BeginAsync(scope, ct);
            var prior = transaction.Prior;
            if (prior is not null && prior.ExpiresAtUtc > clock.GetUtcNow())
            {
                if (prior.RequiresRead && (canRead is null || !await canRead(http, resource)))
                    return Results.NotFound();
                Guard.Against(prior.Fingerprint != fingerprint,
                    "idempotency.payload_mismatch", "The key is already associated with another command payload.", FailureKind.Conflict);
                return new MutationResult(prior, Replayed: true);
            }
            if (reconcile)
                throw new BusinessException("idempotency.outcome_missing", "No retained outcome exists for this operation.", FailureKind.NotFound);

            var result = await next(invocation);
            if (result is not IResult response || result is not IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
                return result;

            // Render the JSON result before committing so serialization failures roll back the mutation.
            var captured = new DefaultHttpContext { RequestServices = services, RequestAborted = ct };
            await using var body = new MemoryStream();
            captured.Response.Body = body;
            await response.ExecuteAsync(captured);
            var outcome = new MutationOutcome
            {
                Scope = scope,
                Fingerprint = fingerprint,
                ExpiresAtUtc = clock.GetUtcNow().AddDays(services.GetRequiredService<IOptions<MutationRetention>>().Value.Days),
                StatusCode = captured.Response.StatusCode,
                ContentType = captured.Response.ContentType,
                Location = captured.Response.Headers.Location.FirstOrDefault(),
                Body = body.ToArray(),
                RequiresRead = responseRequiresRead?.Invoke(response) ?? canRead is not null
            };
            await transaction.CommitAsync(outcome, ct);
            return new MutationResult(outcome, Replayed: false);
        });

    public static void AddBankingMutationRetention(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MutationRetention>().Bind(configuration.GetSection("MutationRetention"))
            .Validate(options => options.Days is >= 1 and <= 90 && options.CleanupIntervalMinutes is >= 1 and <= 1440)
            .ValidateOnStart();
        services.AddHostedService<MutationCleanup>();
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private sealed record MutationResult(MutationOutcome Outcome, bool Replayed) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            http.Response.StatusCode = Outcome.StatusCode;
            http.Response.ContentType = Outcome.ContentType;
            if (Outcome.Location is { } location)
                http.Response.Headers.Location = location;
            http.Response.Headers["Idempotency-Replayed"] = Replayed ? "true" : "false";
            await http.Response.Body.WriteAsync(Outcome.Body, http.RequestAborted);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mutation outcome cleanup failed ({ErrorType}).")]
    private static partial void LogCleanupFailure(ILogger logger, string errorType);

    public sealed class MutationRetention
    {
        public int Days { get; set; } = 7;
        public int CleanupIntervalMinutes { get; set; } = 60;
    }

    private sealed class MutationCleanup(IServiceScopeFactory scopes, IOptions<MutationRetention> retention,
        TimeProvider clock, ILogger<MutationCleanup> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(retention.Value.CleanupIntervalMinutes), clock);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var store = scope.ServiceProvider.GetRequiredService<IMutationOutcomeStore>();
                    await store.DeleteExpiredAsync(clock.GetUtcNow(), stoppingToken);
                }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    LogCleanupFailure(logger, error.GetType().Name);
                }
            }
        }
    }
}
