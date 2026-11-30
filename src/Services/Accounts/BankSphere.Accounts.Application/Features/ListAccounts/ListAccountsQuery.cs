using BankSphere.Accounts.Domain;

namespace BankSphere.Accounts.Application;

public sealed record ListAccountsQuery(string? Search = null, AccountType? Type = null, string? ProductCode = null,
    string? Currency = null, AccountStatus? Status = null, int PageNumber = 1, int PageSize = 25,
    string Sort = "accountNumber", bool Descending = false);
