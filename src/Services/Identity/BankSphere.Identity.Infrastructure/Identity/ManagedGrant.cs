using BankSphere.Security;

namespace BankSphere.Identity.Infrastructure;

public sealed record ManagedGrant(Guid UserId, BankingResource Resource, Guid ResourceId, bool Write);
