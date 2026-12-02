using BankSphere.Identity.Api.Extensions;
using BankSphere.Identity.Application;
using BankSphere.Identity.Infrastructure;
using System.Text.Json.Serialization;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace BankSphere.Identity.Api.Endpoints;

public static class AdministrationEndpoints
{
    public static void MapAdministration(this WebApplication app)
    {
        var admin = app.MapGroup("/identity/administration").RequireAuthorization();
        admin.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });
        admin.MapGet("/capabilities", (HttpContext http, AdministrationAccess access) =>
        {
            if (!DedicatedAccount(http.User)) return new AdministrationCapabilities(false, false, false, false);
            var subject = IdentityEndpointHelpers.UserId(http);
            return new AdministrationCapabilities(access.Allows(subject, "Accounts"), access.Allows(subject, "Roles"),
                access.Allows(subject, "Audit"), access.Allows(subject, "Resources"));
        });

        admin.MapGet("/users", (AdministrationService service, string? search, bool? enabled, bool? confirmed,
            string? sort, int? offset, int? limit, CancellationToken ct) =>
        {
            Guard.Against(search?.Length > 256, "identity.search", "Search must be at most 256 characters.");
            return service.ListUsers(search, enabled, confirmed, sort, offset ?? 0, limit ?? 25, ct);
        }).RequireAuthorization("administration-directory");

        admin.MapGet("/users/{id:guid}", (Guid id, HttpContext http, AdministrationService service, CancellationToken ct) =>
            service.GetUser(IdentityEndpointHelpers.UserId(http), id, ct)).RequireAuthorization("administration-directory");
        admin.MapGet("/roles", (AdministrationService service, CancellationToken ct) =>
            service.ListRoles(ct)).RequireAuthorization("administration-Roles");
        admin.MapGet("/users/{id:guid}/sessions", (Guid id, AdministrationService service, int? offset, int? limit, CancellationToken ct) =>
            service.ListSessions(id, offset ?? 0, limit ?? 25, ct)).RequireAuthorization("administration-Accounts");

        admin.MapPut("/users/{id:guid}/enabled", async (Guid id, EnabledRequest request, HttpContext http, AdministrationService service, CancellationToken ct) =>
        {
            await service.SetEnabled(IdentityEndpointHelpers.UserId(http), id, request.Enabled, Correlation(http), ct);
            return Results.NoContent();
        }).RequireAuthorization("administration-Accounts");
        admin.MapPut("/users/{id:guid}/lockout", async (Guid id, LockoutRequest request, HttpContext http, AdministrationService service, CancellationToken ct) =>
        {
            await service.SetLockout(IdentityEndpointHelpers.UserId(http), id, request.Locked, Correlation(http), ct);
            return Results.NoContent();
        }).RequireAuthorization("administration-Accounts");
        admin.MapDelete("/users/{id:guid}/sessions/{session:length(1,100)}", async (Guid id, string session, HttpContext http,
            AdministrationService service, CancellationToken ct) =>
        {
            await service.Revoke(IdentityEndpointHelpers.UserId(http), id, session, Correlation(http), ct);
            return Results.NoContent();
        }).RequireAuthorization("administration-Accounts");

        foreach (var (method, assigned) in new[] { ("PUT", true), ("DELETE", false) })
        {
            admin.MapMethods("/users/{id:guid}/roles/{role:length(1,64)}", [method], async (Guid id, string role, HttpContext http,
                AdministrationService service, CancellationToken ct) =>
            {
                await service.SetRole(IdentityEndpointHelpers.UserId(http), id, role, assigned, Correlation(http), ct);
                return Results.NoContent();
            }).RequireAuthorization("administration-Roles");
        }

        admin.MapGet("/resource-catalog", (AdministrationAccess access, string? resource, bool? write, int? offset, int? limit) =>
        {
            var skip = offset ?? 0;
            var size = limit ?? 25;
            Guard.Against(skip is < 0 or > 1_000_000 || size is < 1 or > 100, "identity.pagination", "Invalid pagination.");
            var rows = access.Catalog.Where(item => (resource is null || item.Resource.ToString() == resource)
                    && (!write.HasValue || item.Write == write.Value))
                .OrderBy(item => item.Resource).ThenBy(item => item.ResourceId).ThenBy(item => item.Write)
                .Skip(skip).Take(size + 1).ToArray();
            return new AdministrationPage<ManagedResourceGrant>(rows.Take(size).ToArray(), rows.Length > size ? skip + size : null);
        }).RequireAuthorization("administration-Resources");
        admin.MapGet("/users/{id:guid}/grants", (Guid id, AdministrationService service, CancellationToken ct) =>
            service.ListGrants(id, ct)).RequireAuthorization("administration-Resources");
        admin.MapGet("/users/{id:guid}/grant-history", (Guid id, AdministrationService service, int? offset, int? limit, CancellationToken ct) =>
            service.GrantHistory(id, offset ?? 0, limit ?? 25, ct)).RequireAuthorization("administration-Resources");
        foreach (var (method, assigned) in new[] { ("PUT", true), ("DELETE", false) })
        {
            admin.MapMethods("/users/{id:guid}/grants/{resource}/{resourceId:guid}/{mode}", [method], async (
                Guid id, string resource, Guid resourceId, string mode, HttpContext http, AdministrationService service, CancellationToken ct) =>
            {
                if (!Enum.TryParse<BankingResource>(resource, out var kind) || kind.ToString() != resource || mode is not ("read" or "write"))
                    return Results.BadRequest();
                await service.SetGrant(IdentityEndpointHelpers.UserId(http), id, new(kind, resourceId, mode == "write"),
                    assigned, Correlation(http), ct);
                return Results.NoContent();
            }).RequireAuthorization("administration-Resources");
        }

        admin.MapGet("/audit", (AdministrationService service, Guid? actor, Guid? entity, string? domain, string? entityType,
            string? action, DateTimeOffset? from, DateTimeOffset? to, string? outcome, string? correlation, int? offset,
            int? limit, CancellationToken ct) =>
        {
            Guard.Against(from > to || action?.Length > 80 || correlation?.Length > 128 || outcome?.Length > 20,
                "identity.audit_filter", "Invalid audit filter.");
            return domain is not (null or "identity") || entityType is not (null or "user")
                ? Task.FromResult(new AdministrationPage<BankSphere.Identity.Domain.AdministrationAudit>([], null))
                : service.ListAudit(actor, entity, action, from, to, outcome, correlation, offset ?? 0, limit ?? 25, ct);
        }).RequireAuthorization("administration-Audit");
    }

    public static void AddAdministration(this IServiceCollection services, IConfiguration configuration)
    {
        var access = new AdministrationAccess(configuration);
        services.AddSingleton(access);
        services.AddScoped<AdministrationService>();
        services.AddAuthorizationBuilder()
            .AddPolicy("administration-directory", policy => policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser().RequireAssertion(context => DedicatedAccount(context.User) && Guid.TryParse(context.User.FindFirst("sub")?.Value, out var subject)
                    && (access.Allows(subject, "Accounts") || access.Allows(subject, "Roles") || access.Allows(subject, "Resources"))));
        foreach (var duty in new[] { "Accounts", "Roles", "Audit", "Resources" })
            services.AddAuthorizationBuilder().AddPolicy("administration-" + duty, policy =>
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser()
                    .RequireAssertion(context => DedicatedAccount(context.User) && Guid.TryParse(context.User.FindFirst("sub")?.Value, out var subject)
                        && access.Allows(subject, duty)));
    }

    private static bool DedicatedAccount(System.Security.Claims.ClaimsPrincipal user) =>
        user.HasClaim(claim => claim.Type == "scope" && claim.Value.Split(' ').Contains(BankingPermissions.Scope, StringComparer.Ordinal))
        && !user.HasClaim(claim => claim.Type == "role");

    private static string Correlation(HttpContext http) =>
        http.TraceIdentifier[..Math.Min(http.TraceIdentifier.Length, 128)];

    public sealed record EnabledRequest([property: JsonRequired] bool Enabled);
    public sealed record LockoutRequest([property: JsonRequired] bool Locked);
}
