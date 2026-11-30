using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public enum FraudAnalysisFailure { Forbidden, Missing, SourceUnavailable, InvalidSource, InvalidOutput, Stale, StorageUnavailable }

public sealed class FraudAnalysisException(FraudAnalysisFailure failure) : Exception(failure.ToString())
{
    public FraudAnalysisFailure Failure { get; } = failure;
}

public sealed class FraudInvestigationService(IFraudReadGateway reads, IFraudAnalysisRunner agent,
    IFraudAnalysisStore store, TimeProvider clock, IInvestigationMcp? mcp = null)
{
    public async Task<FraudAnalysisResult> AnalyzeAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var evidence = await ReadCaseAsync(caseId, cancellationToken);
        var transaction = mcp is null ? await reads.GetTransactionDetailsAsync(evidence.TransactionId, cancellationToken)
            : await mcp.TransactionAsync(caseId, cancellationToken);
        if (!transaction.IsSynthetic || transaction.Id != evidence.TransactionId
            || transaction.CustomerId != evidence.CustomerId || transaction.AccountId != evidence.AccountId)
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);

        var history = await reads.GetCustomerTransactionHistoryAsync(transaction.Id, cancellationToken);
        var customer = mcp is null ? await reads.GetCustomerRiskProfileAsync(transaction.CustomerId, cancellationToken)
            : await mcp.RiskAsync(caseId, transaction.CustomerId, cancellationToken);
        if (history.CustomerId != transaction.CustomerId || history.TransactionId != transaction.Id
            || customer.CustomerId != transaction.CustomerId || history.Items is null
            || evidence.Indicators is null || evidence.AttachedEvidenceIds is null
            || history.Items.Any(item => item.Id == transaction.Id || item.OccurredAtUtc >= transaction.TransactionDateUtc))
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);

        var policy = FraudAnalysisValidator.Assess(transaction, history, customer, evidence, clock.GetUtcNow());
        var context = new FraudAnalysisContext(transaction, history, customer, evidence, policy);
        var output = await agent.AnalyzeAsync(context, cancellationToken);
        var analysis = FraudAnalysisValidator.Validate(context, output, clock.GetUtcNow());
        await store.SaveAsync(analysis, cancellationToken);
        return analysis;
    }

    public async Task<FraudAnalysisResult?> GetAsync(Guid caseId, CancellationToken cancellationToken)
    {
        var evidence = await ReadCaseAsync(caseId, cancellationToken);
        var analysis = await store.GetAsync(caseId, cancellationToken);
        if (analysis is not null && analysis.CaseId != caseId)
            throw new FraudAnalysisException(FraudAnalysisFailure.StorageUnavailable);
        if (analysis is not null && analysis.CaseVersion != evidence.CaseVersion)
            throw new FraudAnalysisException(FraudAnalysisFailure.Stale);
        return analysis;
    }

    private async Task<FraudCaseEvidence> ReadCaseAsync(Guid caseId, CancellationToken cancellationToken)
    {
        if (caseId == Guid.Empty)
            throw new FraudAnalysisException(FraudAnalysisFailure.Missing);
        var result = mcp is null ? await reads.GetFraudCaseEvidenceAsync(caseId, cancellationToken)
            : await mcp.EvidenceAsync(caseId, cancellationToken);
        if (result.CaseId != caseId || result.CustomerId == Guid.Empty || result.TransactionId == Guid.Empty || result.AccountId == Guid.Empty)
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
        return result;
    }
}
