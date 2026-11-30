using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<FraudEvidenceKind>))]
public enum FraudEvidenceKind { Transaction, HistoricalTransaction, Customer, CustomerRiskProfile, CaseAttachment, CaseIndicator }

public sealed record FraudEvidenceReference(Guid Id, FraudEvidenceKind Kind);
