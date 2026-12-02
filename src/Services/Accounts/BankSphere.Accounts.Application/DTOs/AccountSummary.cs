using BankSphere.Accounts.Domain;

namespace BankSphere.Accounts.Application;

public sealed record AccountSummary(Guid Id, string AccountNumber, string? Iban, string? Bic, string ProductCode,
    string ProductName, AccountType Type, string Currency, AccountStatus Status, OwnershipType? CustomerOwnershipType, long Version);
