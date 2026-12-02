namespace BankSphere.CreditAssessment.Domain;

public sealed record CreditStatusChange(Guid Id, CreditApplicationStatus PreviousStatus,
    CreditApplicationStatus NewStatus, string Actor, string Reason, DateTimeOffset AtUtc, string? AssignedOfficer = null);
