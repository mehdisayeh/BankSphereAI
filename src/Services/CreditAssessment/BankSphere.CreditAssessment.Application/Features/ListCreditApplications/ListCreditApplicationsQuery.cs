using BankSphere.CreditAssessment.Domain;

namespace BankSphere.CreditAssessment.Application;

public sealed record ListCreditApplicationsQuery(string? Search = null, Guid? CustomerId = null,
    CreditApplicationStatus? Status = null, string? LoanProductId = null, string? LoanPurpose = null,
    decimal? MinAmount = null, decimal? MaxAmount = null, string? Currency = null, DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null, string? AssignedCreditOfficerId = null, int PageNumber = 1, int PageSize = 25,
    string Sort = "date", bool Descending = true);
