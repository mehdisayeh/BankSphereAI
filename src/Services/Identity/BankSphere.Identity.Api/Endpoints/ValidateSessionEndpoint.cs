using BankSphere.Identity.Api.Extensions;
using BankSphere.Identity.Infrastructure;
using BankSphere.Security;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Identity.Api.Endpoints;

public static class ValidateSessionEndpoint
{
    public static void MapValidateSession(this RouteGroupBuilder group)
    {
        group.MapGet("/identity/sessions/validate", async (HttpContext http, AdministrationAccess access, IdentityDbContext database,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!access.Enabled || http.Request.Headers[ManagedResourceScope.Header] != "1")
                return Results.NoContent();

            var subject = IdentityEndpointHelpers.UserId(http);
            var grants = await database.ManagedGrants.AsNoTracking().Where(grant => grant.UserId == subject)
                .Select(grant => new ManagedResourceGrant(grant.Resource, grant.ResourceId, grant.Write)).ToArrayAsync(ct);
            http.Response.Headers[ManagedResourceScope.Header] = "1";
            return Results.Ok(new ManagedResourceScope(access.IsAdministrator(subject) ? [] : grants.Where(access.Catalog.Contains).ToArray()));
        }).RequireAuthorization();
    }
}
