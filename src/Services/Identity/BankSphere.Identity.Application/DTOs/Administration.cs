namespace BankSphere.Identity.Application;

public sealed record AdministrationCapabilities(bool Accounts, bool Roles, bool Audit, bool Resources);

public sealed record AdministrationPage<T>(IReadOnlyList<T> Items, int? NextOffset);

public sealed record AdministrationUser(Guid Id, string? Email, string DisplayName, bool Enabled,
    bool EmailConfirmed, DateTimeOffset? LockoutEndUtc, DateTimeOffset CreatedAtUtc);

public sealed record AdministrationUserDetails(AdministrationUser Account, string[] Roles, string[] Permissions, bool CanManage);

public sealed record AdministrationRole(string Name, string[] Permissions);

public sealed record AdministrationSession(string Id, string ClientId, DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastUsedAtUtc, DateTimeOffset ExpiresAtUtc, DateTimeOffset? RevokedAtUtc);
