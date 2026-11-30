using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed record FraudAnalysisContext(FraudTransaction Transaction, FraudHistory History, FraudCustomerRisk Customer,
    FraudCaseEvidence Case, FraudAnalysisDraft PolicyAssessment);
