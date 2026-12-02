
namespace BankSphere.Accounts.Domain;

public sealed record AccountStatusHistory(Guid Id, AccountStatus PreviousStatus, AccountStatus NewStatus, string Reason, string ChangedBy, DateTimeOffset ChangedAtUtc)
{
    public string? Action { get; init; }
    public Guid? RestrictionId { get; init; }
    public long? Version { get; init; }
}
