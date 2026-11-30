using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.Agents.AI.Workflows;

namespace BankSphere.AI.Orchestration;

public sealed record HistoryObservation(FraudHistory Records, decimal? MedianAmount);
public sealed record RiskObservation(FraudCustomerRisk Profile, bool RequiresReview);
public sealed record ConcurrentEvidence(HistoryObservation? History, RiskObservation? Risk, string? PolicyVersion,
    IReadOnlyList<EvidenceBranch> Unavailable);

public sealed class ConcurrentEvidenceWorkflow(IFraudReadGateway reads, TimeProvider clock)
{
    public async Task<ConcurrentEvidence> RunAsync(WorkflowExecutionContext input, CancellationToken cancellationToken)
    {
        var start = ((Func<WorkflowExecutionContext, WorkflowExecutionContext>)(item => item)).BindAsExecutor("evidence-start");
        var history = ((Func<WorkflowExecutionContext, CancellationToken, ValueTask<BranchResult>>)(async (item, token) =>
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, token);
            return await ReadHistory(item, cancellation.Token);
        })).BindAsExecutor("history");
        var risk = ((Func<WorkflowExecutionContext, CancellationToken, ValueTask<BranchResult>>)(async (item, token) =>
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, token);
            return await ReadRisk(item, cancellation.Token);
        })).BindAsExecutor("risk");
        var policy = ((Func<WorkflowExecutionContext, BranchResult>)(_ =>
            new(EvidenceBranch.Policy, PolicyVersion: FraudAnalysisValidator.PolicyVersion))).BindAsExecutor("policy");
        var workflow = new WorkflowBuilder(start).AddFanOutEdge(start, [history, risk, policy])
            .WithOutputFrom(history, risk, policy).Build();

        var results = await WorkflowGraph.ReadOutputsAsync<WorkflowExecutionContext, BranchResult>(workflow, input, cancellationToken);
        if (results.Length != 3 || results.Select(item => item.Branch).Distinct().Count() != 3)
            throw new InvestigationWorkflowException(502, "workflow.incomplete_evidence");
        return new ConcurrentEvidence(results.Single(item => item.Branch == EvidenceBranch.TransactionHistory).History,
            results.Single(item => item.Branch == EvidenceBranch.CustomerRisk).Risk,
            results.Single(item => item.Branch == EvidenceBranch.Policy).PolicyVersion,
            results.Where(item => item.History is null && item.Risk is null && item.PolicyVersion is null)
                .Select(item => item.Branch).Order().ToArray());
    }

    private async ValueTask<BranchResult> ReadHistory(WorkflowExecutionContext input, CancellationToken token)
    {
        try
        {
            var history = await reads.GetCustomerTransactionHistoryAsync(input.Transaction.Id, token);
            if (history.TransactionId != input.Transaction.Id || history.CustomerId != input.Transaction.CustomerId
                || history.Items is null || history.Items.Count > 40 || history.Items.Any(item => item.Id == Guid.Empty
                    || item.Id == input.Transaction.Id || item.OccurredAtUtc >= input.Transaction.TransactionDateUtc))
                throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
            var amounts = history.Items.Select(item => item.Amount).Order().ToArray();
            decimal? median = amounts.Length == 0 ? null
                : (amounts[(amounts.Length - 1) / 2] + amounts[amounts.Length / 2]) / 2;
            return new(EvidenceBranch.TransactionHistory, History: new HistoryObservation(history, median));
        }
        catch (FraudAnalysisException error) when (error.Failure != FraudAnalysisFailure.Forbidden)
        {
            return new(EvidenceBranch.TransactionHistory);
        }
    }

    private async ValueTask<BranchResult> ReadRisk(WorkflowExecutionContext input, CancellationToken token)
    {
        try
        {
            var risk = await reads.GetCustomerRiskProfileAsync(input.Transaction.CustomerId, token);
            if (risk.CustomerId != input.Transaction.CustomerId || string.IsNullOrWhiteSpace(risk.KycStatus))
                throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
            var review = risk.KycStatus != "Verified" || (risk.RiskLevel == "High" && risk.ReassessAtUtc > clock.GetUtcNow());
            return new(EvidenceBranch.CustomerRisk, Risk: new RiskObservation(risk, review));
        }
        catch (FraudAnalysisException error) when (error.Failure != FraudAnalysisFailure.Forbidden)
        {
            return new(EvidenceBranch.CustomerRisk);
        }
    }

    private sealed record BranchResult(EvidenceBranch Branch, HistoryObservation? History = null,
        RiskObservation? Risk = null, string? PolicyVersion = null);
}
