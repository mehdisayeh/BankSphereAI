using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public static class FraudAnalysisValidator
{
    public const string PolicyVersion = "banksphere-synthetic-fraud-review-v1";

    public static FraudAnalysisDraft Assess(FraudTransaction transaction, FraudHistory history, FraudCustomerRisk customer,
        FraudCaseEvidence evidence, DateTimeOffset asOf)
    {
        var findings = new List<FraudFinding>();
        var references = new HashSet<Guid> { transaction.Id };
        var amounts = history.Items.Select(item => item.Amount).Order().ToArray();
        var median = amounts.Length == 0 ? 0m
            : (amounts[(amounts.Length - 1) / 2] + amounts[amounts.Length / 2]) / 2m;
        var absoluteFlag = transaction.Currency is "EUR" or "USD" && transaction.Amount >= 10000m;
        var relativeFlag = amounts.Length >= 3 && median > 0 && transaction.Amount >= median * 3;
        if (absoluteFlag || relativeFlag)
        {
            findings.Add(FraudFinding.UnusualAmount);
            if (relativeFlag)
                foreach (var item in history.Items.Take(2))
                    references.Add(item.Id);
        }

        if (history.HasBeneficiary && !history.BeneficiaryPreviouslySeen && history.PriorBeneficiaryTransactionId is { } prior)
        {
            findings.Add(FraudFinding.NewBeneficiary);
            references.Add(prior);
        }

        if (amounts.Length < 3)
            findings.Add(FraudFinding.MissingHistory);

        var currentHighRisk = customer.RiskLevel == "High" && customer.ReassessAtUtc > asOf;
        if (customer.KycStatus != "Verified" || currentHighRisk)
        {
            findings.Add(FraudFinding.CustomerRiskFlag);
            references.Add(customer.CustomerId);
            if (currentHighRisk && customer.RiskProfileId is { } id)
                references.Add(id);
        }

        var severe = evidence.Indicators.Where(indicator => indicator.Severity is "High" or "Critical").ToArray();
        if (severe.Length != 0)
        {
            findings.Add(FraudFinding.HighSeverityIndicator);
            references.Add(severe[0].Id);
        }

        var risk = absoluteFlag || relativeFlag || currentHighRisk || severe.Length != 0 ? FraudRiskLevel.High
            : findings.Count != 0 ? FraudRiskLevel.Medium : FraudRiskLevel.Low;
        return new FraudAnalysisDraft(evidence.CaseId, risk, findings, references.Order().ToArray(),
            findings.Count == 0 ? FraudRecommendation.StandardReview : FraudRecommendation.ManualReview, true);
    }

    public static FraudAnalysisResult Validate(FraudAnalysisContext context, FraudModelAnalysis output, DateTimeOffset analyzedAt)
    {
        var draft = output.Draft;
        var expected = context.PolicyAssessment;
        var available = Evidence(context.Transaction, context.Case, context.History, context.Customer).ToLookup(reference => reference.Id);
        if (draft is null || draft.CaseId != expected.CaseId || draft.RiskLevel != expected.RiskLevel
            || draft.Recommendation != expected.Recommendation || !draft.RequiresHumanApproval
            || draft.Findings is null || !expected.Findings.Order().SequenceEqual(draft.Findings.Order())
            || draft.EvidenceIds is null || draft.EvidenceIds.Count > available.Count
            || draft.EvidenceIds.Distinct().Count() != draft.EvidenceIds.Count
            || draft.EvidenceIds.Any(id => id == Guid.Empty || !available.Contains(id))
            || expected.EvidenceIds.Except(draft.EvidenceIds).Any()
            || string.IsNullOrWhiteSpace(output.ModelVersion) || output.ModelVersion.Length > 160)
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidOutput);

        var ids = draft.EvidenceIds.Order().ToArray();
        return new FraudAnalysisResult(expected.CaseId, expected.RiskLevel, expected.Findings, ids,
            expected.Recommendation, true, output.ModelVersion, analyzedAt, PolicyVersion, context.Case.CaseVersion,
            ids.SelectMany(id => available[id]).Distinct().ToArray());
    }

    public static IEnumerable<FraudEvidenceReference> Evidence(FraudTransaction transaction, FraudCaseEvidence fraudCase,
        FraudHistory? history, FraudCustomerRisk? customer)
    {
        yield return new(transaction.Id, FraudEvidenceKind.Transaction);
        if (customer is not null)
        {
            yield return new(customer.CustomerId, FraudEvidenceKind.Customer);
            if (customer.RiskProfileId is { } profile)
                yield return new(profile, FraudEvidenceKind.CustomerRiskProfile);
        }
        if (history is not null)
        {
            foreach (var item in history.Items)
                yield return new(item.Id, FraudEvidenceKind.HistoricalTransaction);
            if (history.PriorBeneficiaryTransactionId is { } prior)
                yield return new(prior, FraudEvidenceKind.HistoricalTransaction);
        }
        foreach (var id in fraudCase.AttachedEvidenceIds)
            yield return new(id, FraudEvidenceKind.CaseAttachment);
        foreach (var indicator in fraudCase.Indicators)
            yield return new(indicator.Id, FraudEvidenceKind.CaseIndicator);
    }
}
