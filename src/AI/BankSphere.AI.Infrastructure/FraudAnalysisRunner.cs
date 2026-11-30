using System.Diagnostics;
using System.Text.Json;
using BankSphere.AI.Agents;
using BankSphere.AI.Application;
using BankSphere.AI.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BankSphere.AI.Infrastructure;

internal sealed class FraudAnalysisRunner(FraudAgentFactory factory, IServiceProvider services,
    IOptions<BankingAiOptions> configuration, IHttpContextAccessor http) : IFraudAnalysisRunner
{
    public async Task<FraudModelAnalysis> AnalyzeAsync(FraudAnalysisContext context, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(configuration.Value.Timeout);
        using var activity = BankingAiTelemetry.Source.StartActivity("banking.ai.fraud.analyze");
        activity?.SetTag("gen_ai.agent.name", FraudAgentFactory.AgentName);
        activity?.SetTag("gen_ai.request.model", configuration.Value.Deployment);
        activity?.SetTag("banking.correlation_id", http.HttpContext?.TraceIdentifier);
        var started = Stopwatch.GetTimestamp();
        var outcome = "failed";
        try
        {
            var client = services.GetRequiredService<BudgetedChatClient>();
            var draft = await factory.Create(client, context).AnalyzeAsync(context, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            var model = client.ModelVersion;
            if (string.IsNullOrWhiteSpace(model))
                throw new FraudAnalysisException(FraudAnalysisFailure.InvalidOutput);
            outcome = "completed";
            return new FraudModelAnalysis(draft, model);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new ChatFailureException(ChatFailure.TimedOut);
        }
        catch (JsonException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidOutput);
        }
        catch (Exception error) when (error is not (ChatFailureException or FraudAnalysisException or OperationCanceledException))
        {
            throw new ChatFailureException(ChatFailure.ProviderUnavailable);
        }
        finally
        {
            activity?.SetTag("banking.ai.outcome", outcome);
            BankingAiTelemetry.AgentDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds,
                new KeyValuePair<string, object?>("agent", FraudAgentFactory.AgentName),
                new KeyValuePair<string, object?>("outcome", outcome));
        }
    }
}
