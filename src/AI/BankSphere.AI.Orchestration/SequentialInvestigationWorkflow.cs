using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.Agents.AI.Workflows;

namespace BankSphere.AI.Orchestration;

public sealed class SequentialInvestigationWorkflow(IInvestigationAgentRunner agents, TimeProvider clock, IInvestigationStageAudit? audit = null)
{
    public Task<WorkflowResult> RunAsync(WorkflowExecutionContext input, ConcurrentEvidence evidence, CancellationToken token) =>
        RunAsync(input, evidence, null, token);

    internal async Task<WorkflowResult> RunAsync(WorkflowExecutionContext input, ConcurrentEvidence evidence,
        Func<WorkflowActivity, InvestigationStageResult?, CancellationToken, Task>? record, CancellationToken token)
    {
        var assessment = evidence.History is { } history && evidence.Risk is { } risk && evidence.PolicyVersion is not null
            ? FraudAnalysisValidator.Assess(input.Transaction, history.Records, risk.Profile, input.Case, clock.GetUtcNow()) : null;
        var route = InvestigationRouter.Choose(evidence, assessment);
        var state = new InvestigationProgress(input, evidence, assessment, route, null, []);
        var transaction = Stage(InvestigationStage.Transaction, TransactionInput, record, token);
        var compliance = Stage(InvestigationStage.Compliance, ComplianceInput, record, token);
        var review = Stage(InvestigationStage.Evidence, ReviewInput, record, token);
        var supervisor = Stage(InvestigationStage.Supervisor, SupervisorInput, record, token);
        var report = Stage(InvestigationStage.Report, ReportInput, record, token);
        var workflow = new WorkflowBuilder(transaction).AddEdge(transaction, compliance).AddEdge(compliance, review)
            .AddEdge(review, supervisor);
        foreach (var candidate in Enum.GetValues<InvestigationRoute>())
        {
            var dispatch = ((Func<InvestigationProgress, InvestigationProgress>)(item =>
                item with { NextStep = InvestigationRouter.NextStep(candidate) }))
                .BindAsExecutor("route-" + candidate);
            workflow.AddEdge<InvestigationProgress>(supervisor, dispatch, item => item?.Route == candidate)
                .AddEdge(dispatch, report);
        }

        var output = await WorkflowGraph.ReadOutputsAsync<InvestigationProgress, InvestigationProgress>(
            workflow.WithOutputFrom(report).Build(), state, token);
        if (output.Length != 1 || output[0].Stages.Count != 5 || output[0].NextStep is not { } nextStep)
            throw new InvestigationWorkflowException(502, "workflow.incomplete_report");
        return new WorkflowResult(input.ExecutionId, input.Case.CaseId, input.Case.CaseVersion, route, nextStep,
            evidence.PolicyVersion ?? FraudAnalysisValidator.PolicyVersion, assessment, evidence.Unavailable, output[0].Stages,
            clock.GetUtcNow());
    }

    private ExecutorBinding Stage(InvestigationStage stage, Func<InvestigationProgress, InvestigationStageInput> request,
        Func<WorkflowActivity, InvestigationStageResult?, CancellationToken, Task>? record, CancellationToken runToken) =>
        ((Func<InvestigationProgress, CancellationToken, ValueTask<InvestigationProgress>>)(async (progress, token) =>
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(runToken, token);
            cancellation.Token.ThrowIfCancellationRequested();
            var input = request(progress) with { ExecutionId = progress.Context.ExecutionId, CaseId = progress.Context.Case.CaseId };
            if (record is not null)
                await record(new("stage.started", stage.ToString()), null, cancellation.Token);
            var answer = await agents.RunAsync(input, cancellation.Token);
            if (answer.Stage != input.Stage || answer.Conclusion != input.ExpectedConclusion || answer.EvidenceIds is null
                || answer.EvidenceIds.Distinct().Count() != answer.EvidenceIds.Count
                || answer.EvidenceIds.Except(input.AllowedEvidenceIds).Any()
                || input.RequiredEvidenceIds.Except(answer.EvidenceIds).Any() || string.IsNullOrWhiteSpace(answer.ModelVersion))
                throw new InvestigationWorkflowException(502, "workflow.invalid_agent_output");
            if (audit is not null)
                await audit.RecordAsync(input, answer, cancellation.Token);
            if (record is not null)
                await record(new("stage.completed", stage.ToString()), answer, cancellation.Token);
            return progress with { Stages = [.. progress.Stages, answer] };
        })).BindAsExecutor(stage.ToString());

    private static InvestigationStageInput TransactionInput(InvestigationProgress item)
    {
        var transaction = item.Context.Transaction;
        var history = item.Evidence.History?.Records;
        var historyMissing = history is null || history.Items.Count < 3;
        var findings = item.Assessment?.Findings.Where(code => code is FraudFinding.UnusualAmount or FraudFinding.NewBeneficiary).ToArray();
        var conclusion = historyMissing ? InvestigationConclusion.Missing
            : findings is { Length: > 0 } ? InvestigationConclusion.Review : InvestigationConclusion.Clear;
        var ids = new[] { transaction.Id }.Concat(history?.Items.Select(row => row.Id) ?? []);
        if (history?.PriorBeneficiaryTransactionId is { } prior)
            ids = ids.Append(prior);
        return Input(InvestigationStage.Transaction, conclusion, ids, [transaction.Id],
            new { transaction.Id, transaction.Amount, transaction.Currency, MedianAmount = item.Evidence.History?.MedianAmount,
                ComparisonCount = history?.Items.Count, HasBeneficiary = history?.HasBeneficiary,
                BeneficiaryPreviouslySeen = history?.BeneficiaryPreviouslySeen, findings });
    }

    private static InvestigationStageInput ComplianceInput(InvestigationProgress item)
    {
        var risk = item.Evidence.Risk?.Profile;
        var ids = risk is null ? Array.Empty<Guid>() : new Guid?[] { risk.CustomerId, risk.RiskProfileId }.OfType<Guid>().ToArray();
        return Input(InvestigationStage.Compliance, risk is null ? InvestigationConclusion.Missing
            : item.Evidence.Risk!.RequiresReview
                ? InvestigationConclusion.Review : InvestigationConclusion.Clear,
            ids, risk is null ? [] : [risk.CustomerId], new { Kyc = risk, item.Evidence.PolicyVersion });
    }

    private static InvestigationStageInput ReviewInput(InvestigationProgress item)
    {
        var evidence = item.Context.Case;
        var ids = evidence.AttachedEvidenceIds.Concat(evidence.Indicators.Select(indicator => indicator.Id)).ToArray();
        return Input(InvestigationStage.Evidence,
            item.Evidence.Unavailable.Count != 0 ? InvestigationConclusion.Missing
                : evidence.Indicators.Any(indicator => indicator.Severity is "High" or "Critical")
                    ? InvestigationConclusion.Review : InvestigationConclusion.Clear,
            ids, [], new { evidence.Indicators, evidence.AttachedEvidenceIds, item.Evidence.Unavailable });
    }

    private static InvestigationStageInput SupervisorInput(InvestigationProgress item) =>
        Input(InvestigationStage.Supervisor, InvestigationRouter.Conclusion(item.Route), [], [],
            new { item.Route, Outcomes = item.Stages.Select(stage => new { stage.Stage, stage.Conclusion }) });

    private static InvestigationStageInput ReportInput(InvestigationProgress item)
    {
        var required = item.Assessment?.EvidenceIds ?? [item.Context.Transaction.Id];
        return Input(InvestigationStage.Report, InvestigationRouter.Conclusion(item.Route),
            required.Concat(item.Stages.SelectMany(stage => stage.EvidenceIds)), required,
            new { item.Route, item.NextStep, item.Assessment, item.Evidence.Unavailable, item.Stages });
    }

    private static InvestigationStageInput Input(InvestigationStage stage, InvestigationConclusion conclusion,
        IEnumerable<Guid> allowedIds, IReadOnlyList<Guid> requiredIds, object facts) =>
        new(stage, conclusion, allowedIds.Where(id => id != Guid.Empty).Distinct().ToArray(), requiredIds, facts);

    private sealed record InvestigationProgress(WorkflowExecutionContext Context, ConcurrentEvidence Evidence,
        FraudAnalysisDraft? Assessment, InvestigationRoute Route, InvestigationNextStep? NextStep, IReadOnlyList<InvestigationStageResult> Stages);
}
