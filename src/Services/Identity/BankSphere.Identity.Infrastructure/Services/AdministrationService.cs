using BankSphere.Identity.Application;
using BankSphere.Identity.Domain;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Identity.Infrastructure;

public sealed class AdministrationService(IdentityDbContext database, UserManager<ApplicationUser> users,
    IdentityService identity, AdministrationAccess access, TimeProvider clock)
{
    public Task<AdministrationPage<AdministrationUser>> ListUsers(string? search, bool? enabled, bool? confirmed,
        string? sort, int offset, int limit, CancellationToken ct)
    {
        var query = database.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            var normalized = term.ToUpperInvariant();
            query = query.Where(user => user.DisplayName.Contains(term) || user.NormalizedEmail!.Contains(normalized));
        }
        if (enabled.HasValue) query = query.Where(user => user.IsEnabled == enabled.Value);
        if (confirmed.HasValue) query = query.Where(user => user.EmailConfirmed == confirmed.Value);
        var ordered = sort switch
        {
            null or "email" => query.OrderBy(user => user.NormalizedEmail),
            "email-desc" => query.OrderByDescending(user => user.NormalizedEmail),
            "newest" => query.OrderByDescending(user => user.CreatedAtUtc),
            _ => throw new BusinessException("identity.sort", "Unsupported user sort.")
        };
        return Page(ordered.ThenBy(user => user.Id).Select(user => new AdministrationUser(user.Id, user.Email,
            user.DisplayName, user.IsEnabled, user.EmailConfirmed, user.LockoutEnd, user.CreatedAtUtc)), offset, limit, ct);
    }

    public async Task<AdministrationUserDetails> GetUser(Guid actor, Guid subject, CancellationToken ct)
    {
        var user = await FindUser(subject);
        return new(new(user.Id, user.Email, user.DisplayName, user.IsEnabled, user.EmailConfirmed, user.LockoutEnd, user.CreatedAtUtc),
            (await users.GetRolesAsync(user)).Order(StringComparer.Ordinal).ToArray(), await identity.PermissionsAsync(subject, ct),
            actor != subject && !access.IsAdministrator(subject));
    }

    public async Task<AdministrationRole[]> ListRoles(CancellationToken ct)
    {
        var rows = await (from role in database.Roles.AsNoTracking()
            where BankingPermissions.All.Contains(role.Name!)
            join permission in database.RolePermissions on role.Id equals permission.RoleId into permissions
            from permission in permissions.DefaultIfEmpty()
            orderby role.Name, permission.PermissionName
            select new { role.Name, Permission = permission == null ? null : permission.PermissionName }).ToArrayAsync(ct);
        return rows.GroupBy(row => row.Name!).Select(group =>
            new AdministrationRole(group.Key, group.Select(row => row.Permission).OfType<string>().ToArray())).ToArray();
    }

    public async Task<AdministrationPage<AdministrationSession>> ListSessions(Guid subject, int offset, int limit, CancellationToken ct)
    {
        await FindUser(subject);
        var query = database.RefreshTokens.AsNoTracking().Where(session => session.UserId == subject)
            .OrderByDescending(session => session.CreatedAtUtc).ThenBy(session => session.Id)
            .Select(session => new AdministrationSession(session.Id, session.ClientId, session.CreatedAtUtc,
                session.LastUsedAtUtc, session.ExpiresAtUtc, session.RevokedAtUtc));
        return await Page(query, offset, limit, ct);
    }

    public Task<AdministrationPage<AdministrationAudit>> ListAudit(Guid? actor, Guid? entity, string? action,
        DateTimeOffset? from, DateTimeOffset? to, string? outcome, string? correlation, int offset, int limit, CancellationToken ct)
    {
        var query = database.AdministrationAudits.AsNoTracking();
        if (actor.HasValue) query = query.Where(item => item.ActorId == actor.Value);
        if (entity.HasValue) query = query.Where(item => item.EntityId == entity.Value);
        if (action is not null) query = query.Where(item => item.Action == action);
        if (from.HasValue) query = query.Where(item => item.OccurredAtUtc >= from.Value);
        if (to.HasValue) query = query.Where(item => item.OccurredAtUtc <= to.Value);
        if (outcome is not null) query = query.Where(item => item.Outcome == outcome);
        if (correlation is not null) query = query.Where(item => item.CorrelationId == correlation);
        return Page(query.OrderByDescending(item => item.OccurredAtUtc).ThenBy(item => item.Id), offset, limit, ct);
    }

    public Task SetEnabled(Guid actor, Guid subject, bool enabled, string correlation, CancellationToken ct) =>
        Change(actor, subject, enabled ? "account.activated" : "account.deactivated", correlation, async user =>
        {
            Guard.Against(enabled && !user.EmailConfirmed, "identity.unconfirmed", "Activation requires email confirmation.", FailureKind.Conflict);
            if (user.IsEnabled == enabled) return null;
            user.IsEnabled = enabled;
            Ensure(await users.UpdateAsync(user));
            return (!enabled ? "enabled" : "disabled", enabled ? "enabled" : "disabled");
        }, ct);

    public Task SetLockout(Guid actor, Guid subject, bool locked, string correlation, CancellationToken ct) =>
        Change(actor, subject, locked ? "account.locked" : "account.unlocked", correlation, async user =>
        {
            var previous = user.LockoutEnd;
            if (locked)
            {
                Ensure(await users.SetLockoutEnabledAsync(user, true));
                Ensure(await users.SetLockoutEndDateAsync(user, clock.GetUtcNow().AddYears(50)));
            }
            else
            {
                user.LockoutEnd = null;
                user.AccessFailedCount = 0;
                Ensure(await users.UpdateAsync(user));
            }
            return (previous?.ToString("O"), user.LockoutEnd?.ToString("O"));
        }, ct);

    public Task SetRole(Guid actor, Guid subject, string role, bool assigned, string correlation, CancellationToken ct) =>
        Change(actor, subject, assigned ? "role.assigned" : "role.revoked", correlation, async user =>
        {
            Guard.Against(!BankingPermissions.All.Contains(role, StringComparer.Ordinal), "identity.role", "Unknown banking role.");
            if (await users.IsInRoleAsync(user, role) == assigned) return null;
            if (assigned)
            {
                Guard.Against(!user.IsEnabled || !user.EmailConfirmed, "identity.account", "Role assignment requires an enabled, confirmed account.", FailureKind.Conflict);
                var conflicting = role switch { "banking-operator" => "fraud-reviewer", "fraud-reviewer" => "banking-operator", _ => null };
                Guard.Against(conflicting is not null && await users.IsInRoleAsync(user, conflicting), "identity.duties",
                    "Operator and fraud reviewer duties require separate accounts.", FailureKind.Conflict);
            }
            Ensure(assigned ? await users.AddToRoleAsync(user, role) : await users.RemoveFromRoleAsync(user, role));
            return (assigned ? null : role, assigned ? role : null);
        }, ct);

    public async Task<ManagedResourceGrant[]> ListGrants(Guid subject, CancellationToken ct)
    {
        await FindUser(subject);
        return await database.ManagedGrants.AsNoTracking().Where(grant => grant.UserId == subject)
            .OrderBy(grant => grant.Resource).ThenBy(grant => grant.ResourceId).ThenBy(grant => grant.Write)
            .Select(grant => new ManagedResourceGrant(grant.Resource, grant.ResourceId, grant.Write)).ToArrayAsync(ct);
    }

    public Task<AdministrationPage<AdministrationAudit>> GrantHistory(Guid subject, int offset, int limit, CancellationToken ct) =>
        Page(database.AdministrationAudits.AsNoTracking().Where(item => item.EntityId == subject &&
            (item.Action == "grant.assigned" || item.Action == "grant.revoked"))
            .OrderByDescending(item => item.OccurredAtUtc).ThenBy(item => item.Id), offset, limit, ct);

    public Task SetGrant(Guid actor, Guid subject, ManagedResourceGrant grant, bool assigned, string correlation, CancellationToken ct) =>
        Change(actor, subject, assigned ? "grant.assigned" : "grant.revoked", correlation, async user =>
        {
            Guard.Against(grant.ResourceId == Guid.Empty || !Enum.IsDefined(grant.Resource) || grant.Resource == BankingResource.FraudHistories,
                "identity.grant", "Unknown resource or invalid identifier.");
            Guard.Against(assigned && !access.Catalog.Contains(grant), "identity.grant_catalog",
                "The resource and access type require deployment approval.", FailureKind.Forbidden);
            Guard.Against(assigned && (!user.IsEnabled || !user.EmailConfirmed), "identity.account",
                "Grant assignment requires an enabled, confirmed account.", FailureKind.Conflict);
            var current = await database.ManagedGrants.FindAsync([subject, grant.Resource, grant.ResourceId, grant.Write], ct);
            if ((current is not null) == assigned) return null;
            if (assigned) database.ManagedGrants.Add(new(subject, grant.Resource, grant.ResourceId, grant.Write));
            else database.ManagedGrants.Remove(current!);
            var state = $"{grant.Resource}/{grant.ResourceId:D}/{(grant.Write ? "write" : "read")}";
            return (assigned ? null : state, assigned ? state : null);
        }, ct);

    public Task Revoke(Guid actor, Guid subject, string session, string correlation, CancellationToken ct) =>
        Change(actor, subject, "session.revoked", correlation, async user =>
        {
            var family = await database.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(
                item => item.UserId == user.Id && item.Id == session, ct)
                ?? throw new BusinessException("identity.session", "Session does not exist.", FailureKind.NotFound);
            if (family.RevokedAtUtc.HasValue) return null;
            await identity.RevokeSessionsAsync(user.Id, session, ct);
            return (null, "revoked");
        }, ct, invalidateAll: false);

    private async Task Change(Guid actor, Guid subject, string action, string correlation,
        Func<ApplicationUser, Task<(string? Previous, string? Result)?>> update, CancellationToken ct, bool invalidateAll = true)
    {
        Guard.Against(actor == subject || access.IsAdministrator(subject), "identity.admin_target",
            "Administration requires a separate, non-administrative target.", FailureKind.Forbidden);
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        var state = await update(await FindUser(subject));
        if (state.HasValue)
        {
            if (invalidateAll) await identity.RevokeSessionsAsync(subject, null, ct);
            database.AdministrationAudits.Add(new(Guid.NewGuid(), actor, subject, action, clock.GetUtcNow(),
                "succeeded", correlation, state.Value.Previous, state.Value.Result));
            await database.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    private async Task<ApplicationUser> FindUser(Guid subject) => await users.FindByIdAsync(subject.ToString())
        ?? throw new BusinessException("identity.user", "User unavailable.", FailureKind.NotFound);

    private static void Ensure(IdentityResult result) => Guard.Against(!result.Succeeded, "identity.concurrent-update",
        "Identity changed. Reload the user and retry.", FailureKind.Conflict);

    private static async Task<AdministrationPage<T>> Page<T>(IQueryable<T> query, int offset, int limit, CancellationToken ct)
    {
        Guard.Against(offset is < 0 or > 1_000_000 || limit is < 1 or > 100, "identity.pagination", "Invalid pagination.");
        var rows = await query.Skip(offset).Take(limit + 1).ToArrayAsync(ct);
        return new(rows.Take(limit).ToArray(), rows.Length > limit ? offset + limit : null);
    }
}
