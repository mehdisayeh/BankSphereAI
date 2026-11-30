using System.Diagnostics;
using BankSphere.AI.Application;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;

namespace BankSphere.AI.Agents;

public sealed class FraudAgentFactory(IFraudReadGateway reads, IAuthorizationService authorization, IHttpContextAccessor http, IInvestigationMcp? mcp = null)
{
    public const string AgentName = "FraudInvestigationAgent";

    public FraudAgent Create(IChatClient client, FraudAnalysisContext context)
    {
        return new FraudAgent(new ChatClientAgent(client, new ChatClientAgentOptions
        {
            Name = AgentName,
            ChatOptions = new ChatOptions
            {
                Instructions = FraudAgentInstructions.Text,
                Tools =
                [
                    Tool(nameof(reads.GetTransactionDetailsAsync), "Read the flagged synthetic transaction.",
                        token => mcp is null ? reads.GetTransactionDetailsAsync(context.Transaction.Id, token) : mcp.TransactionAsync(context.Case.CaseId, token)),
                    Tool(nameof(reads.GetCustomerTransactionHistoryAsync), "Read the bounded comparison history and beneficiary observations for this case.",
                        token => reads.GetCustomerTransactionHistoryAsync(context.Transaction.Id, token)),
                    Tool(nameof(reads.GetCustomerRiskProfileAsync), "Read the customer's recorded risk and KYC indicators.",
                        token => mcp is null ? reads.GetCustomerRiskProfileAsync(context.Customer.CustomerId, token) : mcp.RiskAsync(context.Case.CaseId, context.Customer.CustomerId, token)),
                    Tool(nameof(reads.GetFraudCaseEvidenceAsync), "Read evidence and indicator identifiers authorized for this case.",
                        token => mcp is null ? reads.GetFraudCaseEvidenceAsync(context.Case.CaseId, token) : mcp.EvidenceAsync(context.Case.CaseId, token))
                ]
            }
        }));
    }

    private AIFunction Tool<T>(string name, string description, Func<CancellationToken, Task<T>> read) =>
        AIFunctionFactory.Create(async (CancellationToken token) =>
        {
            var started = Stopwatch.GetTimestamp();
            using var activity = BankingAiTelemetry.Source.StartActivity("banking.ai.fraud.tool");
            activity?.SetTag("banking.ai.tool", name);
            var outcome = "denied";
            try
            {
                token.ThrowIfCancellationRequested();
                var user = http.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true ||
                    !(await authorization.AuthorizeAsync(user, null, "banking-reader")).Succeeded ||
                    !(await authorization.AuthorizeAsync(user, null, "fraud-reviewer")).Succeeded)
                    return (object)new { error = "Evidence access denied." };

                outcome = "failed";
                var value = await read(token);
                outcome = "completed";
                return value!;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                return (object)new { error = "Evidence unavailable." };
            }
            finally
            {
                activity?.SetTag("banking.ai.outcome", outcome);
                BankingAiTelemetry.ToolDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds,
                    new KeyValuePair<string, object?>("tool", name), new KeyValuePair<string, object?>("outcome", outcome));
            }
        }, name, description);
}
