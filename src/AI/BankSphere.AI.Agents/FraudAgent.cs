using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.Agents.AI;

namespace BankSphere.AI.Agents;

public sealed class FraudAgent(AIAgent agent)
{
    public async Task<FraudAnalysisDraft> AnalyzeAsync(FraudAnalysisContext context, CancellationToken cancellationToken)
    {
        var input = JsonSerializer.Serialize(new
        {
            policyVersion = FraudAnalysisValidator.PolicyVersion,
            purpose = "Assist an investigator with the currently selected synthetic case.",
            policy = "Prioritize review for unusual amounts, a beneficiary not observed in the prior window, insufficient comparison history, current customer risk, or severe case indicators. Human approval is mandatory.",
            assessment = context.PolicyAssessment
        }, JsonSerializerOptions.Web);
        var response = await agent.RunAsync<FraudAnalysisDraft>(input, serializerOptions: JsonSerializerOptions.Web,
            cancellationToken: cancellationToken);
        return response.Result ?? throw new FraudAnalysisException(FraudAnalysisFailure.InvalidOutput);
    }
}
