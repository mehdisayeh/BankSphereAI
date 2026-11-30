using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using BankSphere.AI.Agents;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.AI;

namespace BankSphere.AI.Infrastructure;

internal sealed class BankingSupportChat(IServiceProvider services, IOptions<BankingAiOptions> configuration,
    IHttpContextAccessor http) : IBankingSupportChat
{
    private readonly BankingAiOptions settings = configuration.Value;

    public Task<BankingSupportAnswer> RunAsync(string message, CancellationToken cancellationToken) =>
        RunWithHistoryAsync(message, [], cancellationToken);

    public async Task<BankingSupportAnswer> RunWithHistoryAsync(string message, IReadOnlyList<AgentSessionMessage> history,
        CancellationToken cancellationToken)
    {
        Validate(message);
        using var execution = new Execution(settings, http.HttpContext?.TraceIdentifier, cancellationToken);
        try
        {
            var messages = history.Select(item => new ChatMessage(item.Role == "user" ? ChatRole.User : ChatRole.Assistant, item.Text))
                .Append(new ChatMessage(ChatRole.User, message));
            var result = await ResolveAgent().RunAsync<BankingSupportAnswer>(messages,
                serializerOptions: JsonSerializerOptions.Web, cancellationToken: execution.Token);
            execution.Token.ThrowIfCancellationRequested();
            if (result.Result is not { } answer || string.IsNullOrWhiteSpace(answer.Answer))
                throw new ChatFailureException(ChatFailure.InvalidProviderResponse);
            execution.Outcome = "completed";
            return answer;
        }
        catch (Exception error)
        {
            throw execution.Failure(error);
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(string message, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Validate(message);
        using var execution = new Execution(settings, http.HttpContext?.TraceIdentifier, cancellationToken);
        var stream = OpenStream(message, execution);
        var disposed = false;
        try
        {
            while (await ReadAsync(stream, execution))
            {
                if (!string.IsNullOrEmpty(stream.Current.Text))
                    yield return stream.Current.Text;
            }
        }
        finally
        {
            disposed = await TryDisposeAsync(stream);
        }
        if (!disposed)
            throw execution.Failure(new ChatFailureException(ChatFailure.ProviderUnavailable));
        execution.Outcome = "completed";
    }

    private static async ValueTask<bool> TryDisposeAsync(IAsyncDisposable stream)
    {
        try
        {
            await stream.DisposeAsync();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private IAsyncEnumerator<AgentResponseUpdate> OpenStream(string message, Execution execution)
    {
        try
        {
            return ResolveAgent().RunStreamingAsync(message, cancellationToken: execution.Token).GetAsyncEnumerator(execution.Token);
        }
        catch (Exception error) { throw execution.Failure(error); }
    }

    private static async ValueTask<bool> ReadAsync(IAsyncEnumerator<AgentResponseUpdate> stream, Execution execution)
    {
        try
        {
            var available = await stream.MoveNextAsync();
            execution.Token.ThrowIfCancellationRequested();
            return available;
        }
        catch (Exception error) { throw execution.Failure(error); }
    }

    private AIAgent ResolveAgent() => services.GetRequiredKeyedService<AIAgent>(BankingAgentRegistration.BankingSupportAgent);

    private void Validate(string message)
    {
        if (string.IsNullOrWhiteSpace(message) || Encoding.UTF8.GetByteCount(message) > settings.MaxMessageBytes)
            throw new ChatFailureException(ChatFailure.InvalidMessage);
    }

    private sealed class Execution : IDisposable
    {
        private readonly CancellationToken caller;
        private readonly CancellationTokenSource deadline;
        private readonly Activity? activity;
        private readonly long started = Stopwatch.GetTimestamp();
        private readonly string? deployment;

        public Execution(BankingAiOptions settings, string? correlationId, CancellationToken caller)
        {
            this.caller = caller;
            deployment = settings.Deployment;
            deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);
            deadline.CancelAfter(settings.Timeout);
            activity = BankingAiTelemetry.Source.StartActivity("banking.ai.agent");
            activity?.SetTag("gen_ai.agent.name", BankingAgentRegistration.BankingSupportAgent);
            activity?.SetTag("gen_ai.request.model", deployment);
            activity?.SetTag("banking.correlation_id", correlationId);
        }

        public CancellationToken Token => deadline.Token;
        public string Outcome { get; set; } = "interrupted";

        public Exception Failure(Exception error)
        {
            if (caller.IsCancellationRequested)
            {
                Outcome = "cancelled";
                return new OperationCanceledException(caller);
            }

            var failure = deadline.IsCancellationRequested ? ChatFailure.TimedOut
                : error is ChatFailureException known ? known.Failure
                : error is JsonException ? ChatFailure.InvalidProviderResponse
                : ChatFailure.ProviderUnavailable;
            Outcome = failure.ToString();
            activity?.SetStatus(ActivityStatusCode.Error);
            return new ChatFailureException(failure);
        }

        public void Dispose()
        {
            if (caller.IsCancellationRequested && Outcome == "interrupted")
                Outcome = "cancelled";
            activity?.SetTag("banking.ai.outcome", Outcome);
            activity?.Dispose();
            deadline.Dispose();
            BankingAiTelemetry.AgentDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds,
                new KeyValuePair<string, object?>("deployment", deployment), new KeyValuePair<string, object?>("outcome", Outcome));
        }
    }
}
