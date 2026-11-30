using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace BankSphere.McpServer;

public sealed record ToolError(string Code, string CorrelationId);
public sealed record ToolOutput<T>(T? Data, ToolError? Error) where T : class;
public sealed record CaseStatus(Guid Id, string Status, bool IsActive, DateTimeOffset ReviewDueAtUtc, long Version);
public sealed record CreditSummary(Guid Id, Guid CustomerId, string Status, decimal RequestedAmount, string Currency, int TermMonths);
public sealed record PolicyMatches(IReadOnlyList<KnowledgeSearchHit> Matches);

internal sealed class ToolFailure(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed partial class BankingToolAccess(IHttpContextAccessor accessor, IAuthorizationService authorization,
    IHttpClientFactory clients, IOptions<McpAccessOptions> configuration, ILogger<BankingToolAccess> logger)
{
    private ClaimsPrincipal User => accessor.HttpContext!.User;

    internal static void AddClients(WebApplicationBuilder builder)
    {
        foreach (var (name, service) in new[] { ("Transactions", "transactions"), ("Customers", "customers"),
            ("Cases", "fraudinvestigation"), ("Credit", "creditassessment"), ("Knowledge", "ai") })
        {
            builder.Services.AddHttpClient(name, client =>
            {
                var uri = new Uri(builder.Configuration[$"Services:{name}"] ?? $"https://banksphere-{service}-api");
                if ((!builder.Environment.IsDevelopment() && uri.Scheme != Uri.UriSchemeHttps)
                    || uri.Scheme is not ("http" or "https") || uri.AbsolutePath != "/"
                    || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                    throw new InvalidOperationException("Invalid MCP banking endpoint.");
                client.BaseAddress = uri;
                client.Timeout = Timeout.InfiniteTimeSpan;
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
                .AddHttpMessageHandler<BearerForwardingHandler>()
                .RemoveAllLoggers();
        }
    }

    internal async Task<CallToolResult> RunAsync<T>(string tool, Func<CancellationToken, Task<T>> action, CancellationToken token, Guid? caseId = null, Guid? resourceId = null)
        where T : class
    {
        var started = Stopwatch.GetTimestamp();
        var correlation = accessor.HttpContext!.TraceIdentifier;
        var subject = User.FindFirstValue("sub");
        var outcome = "failed";
        using var remaining = CancellationTokenSource.CreateLinkedTokenSource(token, accessor.HttpContext.RequestAborted);
        remaining.CancelAfter(configuration.Value.Timeout);
        try
        {
            if (string.IsNullOrWhiteSpace(subject))
                throw new ToolFailure("forbidden");
            var result = Result(new ToolOutput<T>(await action(remaining.Token), null));
            outcome = "completed";
            return result;
        }
        catch (ToolFailure error) { outcome = error.Code; }
        catch (OperationCanceledException) when (token.IsCancellationRequested || accessor.HttpContext.RequestAborted.IsCancellationRequested)
        {
            outcome = "cancelled";
            throw;
        }
        catch (OperationCanceledException) when (remaining.IsCancellationRequested) { outcome = "timeout"; }
        catch (Exception error) when (error is HttpRequestException or JsonException or NotSupportedException or OperationCanceledException)
        {
            outcome = "dependency_unavailable";
        }
        finally
        {
            new SecurityAuditScope($"mcp.{tool}", resourceId, caseId, Outcome: outcome).Apply(accessor.HttpContext);
            Audit(logger, tool, subject ?? "missing", correlation, Activity.Current?.TraceId.ToString(), outcome,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        return Result(new ToolOutput<T>(null, new ToolError($"mcp.{outcome}", correlation)));
    }

    internal async Task<FraudCaseEvidence> CaseAsync(Guid caseId, CancellationToken token)
    {
        ValidateId(caseId);
        await RequireAsync("fraud-reviewer");
        if (!configuration.Value.Grants.TryGetValue(User.FindFirstValue("sub")!, out var grant) || !grant.Cases.Contains(caseId))
            throw new ToolFailure("forbidden");
        var item = await ReadAsync<FraudCaseEvidence>("Cases", $"/investigations/{caseId:D}/mcp-evidence", token);
        if (item.CaseId != caseId || item.TransactionId == Guid.Empty || item.CustomerId == Guid.Empty)
            throw new ToolFailure("dependency_unavailable");
        return item;
    }

    internal async Task<CreditSummary> CreditAsync(Guid id, CancellationToken token)
    {
        ValidateId(id);
        await RequireAsync("credit-officer");
        if (!configuration.Value.Grants.TryGetValue(User.FindFirstValue("sub")!, out var grant) || !grant.CreditApplications.Contains(id))
            throw new ToolFailure("forbidden");
        var item = await ReadAsync<CreditSummary>("Credit", $"/credit-applications/{id:D}/mcp-summary", token);
        return item.Id == id ? item : throw new ToolFailure("dependency_unavailable");
    }

    internal async Task<PolicyMatches> SearchAsync(string? query, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 1200 || query.Any(char.IsControl))
            throw new ToolFailure("invalid_input");
        if (!(await authorization.AuthorizeAsync(User, null, "compliance-officer")).Succeeded)
            await RequireAsync("fraud-reviewer");
        var hits = await ReadAsync<KnowledgeSearchHit[]>("Knowledge", "/api/knowledge/search", token, new KnowledgeQuery(query));
        return new PolicyMatches(hits);
    }

    internal async Task<T> ReadAsync<T>(string clientName, string path, CancellationToken token, object? body = null) where T : class
    {
        using var client = clients.CreateClient(clientName);
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, token);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            throw new ToolFailure("forbidden");
        if (response.StatusCode == HttpStatusCode.BadRequest && body is not null)
            throw new ToolFailure("invalid_input");
        if (!response.IsSuccessStatusCode)
            throw new ToolFailure("dependency_unavailable");
        return await response.Content.ReadFromJsonAsync<T>(token) ?? throw new ToolFailure("dependency_unavailable");
    }

    private async Task RequireAsync(string policy)
    {
        if (!(await authorization.AuthorizeAsync(User, null, policy)).Succeeded)
            throw new ToolFailure("forbidden");
    }

    internal static void ValidateId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ToolFailure("invalid_input");
    }

    private static CallToolResult Result<T>(ToolOutput<T> value) where T : class
    {
        var json = JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
        return new CallToolResult
        {
            IsError = value.Error is not null,
            StructuredContent = json,
            Content = [new TextContentBlock { Text = json.GetRawText() }]
        };
    }

    [LoggerMessage(EventId = 910, Level = LogLevel.Information,
        Message = "MCP tool {Tool} caller {Subject} correlation {CorrelationId} trace {TraceId} outcome {Outcome} duration {DurationMs} ms")]
    private static partial void Audit(ILogger logger, string tool, string subject, string correlationId, string? traceId,
        string outcome, double durationMs);
}
