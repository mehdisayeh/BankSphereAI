using System.Security.Claims;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BankSphere.ServiceDefaults;

public static class OperationalAuditEndpoints
{
    public static void MapOperationalAudit<TContext>(this RouteGroupBuilder group, string domain, string entityType,
        BankingResource resource, params string[] policies) where TContext : class, IOperationalAuditStore
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.Method is "POST" or "PUT" or "PATCH" or "DELETE" &&
                http.User.FindFirstValue("sub") is { } actor && Guid.TryParse(actor, out _) &&
                http.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } route })
            {
                var store = http.RequestServices.GetRequiredService<TContext>();
                store.SetAuditCommand(new(actor, domain, entityType, http.Request.Method + " " + route, http.TraceIdentifier));
            }
            return await next(context);
        });

        group.MapGet("/operations/audit/" + domain, async ([AsParameters] OperationalAuditFilters filters,
            HttpContext http, TContext store, CancellationToken ct) =>
        {
            var offset = filters.Offset ?? 0;
            var limit = filters.Limit ?? 25;
            Guard.Against(offset is < 0 or > 1_000_000 || limit is < 1 or > 100 || filters.From > filters.To
                || filters.Actor?.Length > 100 || filters.Action?.Length > 200 || filters.Correlation?.Length > 128 ||
                filters.Outcome?.Length > 20 || filters.EntityType?.Length > 40 || filters.Domain?.Length > 40,
                "audit.filters", "Invalid audit filters.");
            var ids = http.BankingCollectionReadIds(resource);
            if (ids.Count == 0 || (filters.EntityType is not null && filters.EntityType != entityType) ||
                (filters.Domain is not null && filters.Domain != domain))
                return new OperationalAuditPage([], null);

            return await store.ReadAuditAsync(ids, new(filters.Actor, filters.Entity, filters.Action,
                filters.From, filters.To, filters.Outcome, filters.Correlation, offset, limit), ct);
        }).RequireAuthorization(policies).RequiresScopedBankingCollection(resource);
    }

    public sealed record OperationalAuditFilters(string? Actor, Guid? Entity, string? Domain, string? EntityType,
        string? Action, DateTimeOffset? From, DateTimeOffset? To, string? Outcome, string? Correlation, int? Offset, int? Limit);
}
