using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<FraudRiskLevel>))]
public enum FraudRiskLevel
{
    [JsonStringEnumMemberName("LOW")] Low,
    [JsonStringEnumMemberName("MEDIUM")] Medium,
    [JsonStringEnumMemberName("HIGH")] High
}

[JsonConverter(typeof(JsonStringEnumConverter<FraudRecommendation>))]
public enum FraudRecommendation
{
    [JsonStringEnumMemberName("STANDARD_REVIEW")] StandardReview,
    [JsonStringEnumMemberName("MANUAL_REVIEW")] ManualReview
}

[JsonConverter(typeof(JsonStringEnumConverter<FraudFinding>))]
public enum FraudFinding
{
    [JsonStringEnumMemberName("UNUSUAL_AMOUNT")] UnusualAmount,
    [JsonStringEnumMemberName("NEW_BENEFICIARY")] NewBeneficiary,
    [JsonStringEnumMemberName("MISSING_HISTORY")] MissingHistory,
    [JsonStringEnumMemberName("CUSTOMER_RISK_FLAG")] CustomerRiskFlag,
    [JsonStringEnumMemberName("HIGH_SEVERITY_INDICATOR")] HighSeverityIndicator
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FraudAnalysisDraft(
    [property: JsonRequired] Guid CaseId,
    [property: JsonRequired] FraudRiskLevel RiskLevel,
    [property: JsonRequired] IReadOnlyList<FraudFinding> Findings,
    [property: JsonRequired] IReadOnlyList<Guid> EvidenceIds,
    [property: JsonRequired] FraudRecommendation Recommendation,
    [property: JsonRequired] bool RequiresHumanApproval);

public sealed record FraudAnalysisResult(Guid CaseId, FraudRiskLevel RiskLevel, IReadOnlyList<FraudFinding> Findings,
    IReadOnlyList<Guid> EvidenceIds, FraudRecommendation Recommendation, bool RequiresHumanApproval,
    string ModelVersion, DateTimeOffset AnalyzedAtUtc, string PolicyVersion, long CaseVersion,
    IReadOnlyList<FraudEvidenceReference> Evidence);
