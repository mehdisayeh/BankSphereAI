using BankSphere.SharedKernel;

namespace BankSphere.FraudInvestigation.Application;

public sealed class GetFraudInvestigationHandler(IFraudCaseRepository repository)
{
    public async Task<FraudDetails> Handle(Guid id, CancellationToken cancellationToken) => FraudDetails.From(
        await repository.FindAsync(Guard.Id(id, "Investigation"), cancellationToken) ?? throw new BusinessException("fraud.not_found", "Investigation does not exist.", FailureKind.NotFound));

    public async Task<FraudAnalysisStatus> GetAnalysisStatusAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await repository.FindAsync(Guard.Id(id, "Investigation"), cancellationToken)
            ?? throw new BusinessException("fraud.not_found", "Investigation does not exist.", FailureKind.NotFound);
        return new FraudAnalysisStatus(item.Id, item.Status.ToString(), item.IsActive, item.ReviewDueAtUtc, item.Version);
    }

    public async Task<FraudAnalysisEvidence> GetAnalysisEvidenceAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await repository.FindAsync(Guard.Id(id, "Investigation"), cancellationToken)
            ?? throw new BusinessException("fraud.not_found", "Investigation does not exist.", FailureKind.NotFound);
        return new FraudAnalysisEvidence(item.Id, item.TransactionId, item.CustomerId, item.AccountId, item.Version,
            item.Evidence.OrderByDescending(evidence => evidence.CollectedAtUtc).ThenBy(evidence => evidence.Id)
                .Take(20).Select(evidence => evidence.Id).ToArray(),
            item.Indicators.OrderByDescending(indicator => indicator.DetectedAtUtc).ThenBy(indicator => indicator.Id)
                .Take(20).Select(indicator => new FraudAnalysisIndicator(indicator.Id, indicator.Severity.ToString())).ToArray());
    }
}

public sealed record FraudAnalysisEvidence(Guid CaseId, Guid TransactionId, Guid CustomerId, Guid AccountId, long CaseVersion,
    IReadOnlyList<Guid> AttachedEvidenceIds, IReadOnlyList<FraudAnalysisIndicator> Indicators);

public sealed record FraudAnalysisIndicator(Guid Id, string Severity);

public sealed record FraudAnalysisStatus(Guid Id, string Status, bool IsActive, DateTimeOffset ReviewDueAtUtc, long Version);
