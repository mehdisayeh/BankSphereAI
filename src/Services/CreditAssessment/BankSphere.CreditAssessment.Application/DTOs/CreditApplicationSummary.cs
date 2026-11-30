using BankSphere.CreditAssessment.Domain;

namespace BankSphere.CreditAssessment.Application;

public sealed record CreditApplicationSummary(Guid Id, string ApplicationNumber, Guid CustomerId,
    string LoanProductId, string LoanPurpose, decimal RequestedAmount, string Currency, int TermMonths,
    CreditApplicationStatus Status, DateTimeOffset? SubmittedAtUtc, string? AssignedCreditOfficerId);
