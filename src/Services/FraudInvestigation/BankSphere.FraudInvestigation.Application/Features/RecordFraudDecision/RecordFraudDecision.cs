using System.Text.Json.Serialization;
using BankSphere.FraudInvestigation.Domain;

namespace BankSphere.FraudInvestigation.Application;

public sealed record RecordFraudDecision([property: JsonRequired] FraudDecisionClassification Classification, string Rationale, string EvidenceReference, long ExpectedVersion);
