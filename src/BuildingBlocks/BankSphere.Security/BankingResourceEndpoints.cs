using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BankSphere.Security;

internal sealed record OperationalWrite;

public enum BankingResource
{
    Customers,
    Accounts,
    Transactions,
    FraudCases,
    CreditApplications,
    ComplianceCases,
    FraudHistories,
    AiApprovals
}

public static class BankingResourceEndpoints
{
    public static RouteGroupBuilder RequireBankingResources(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (invocation, next) =>
        {
            var http = invocation.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            var metadata = http.GetEndpoint()?.Metadata;
            if (metadata is null || metadata.GetMetadata<IAllowAnonymous>() is not null
                || !metadata.GetOrderedMetadata<IAuthorizeData>().Any(policy => !string.IsNullOrEmpty(policy.Policy))
                || !TryResolveGrants(http, out var grants))
                return Results.NotFound();

            var rules = metadata.GetOrderedMetadata<ResourceRule>();
            var collection = metadata.GetMetadata<CollectionReadRule>();
            if (collection is null ? rules.Count == 0 : !HttpMethods.IsGet(http.Request.Method))
                return Results.NotFound();
            foreach (var rule in rules)
            {
                var targets = rule.Resolve(invocation);
                if (targets.Length == 0 && (!rule.IndependentCreation || collection is not null))
                    return Results.NotFound();
                if (targets.Any(target => target.Id == Guid.Empty || (collection is not null && target.Write)
                    || !grants.Allows(target.Resource, target.Id, target.Write)))
                    return Results.NotFound();
            }
            if (collection is not null)
                http.Features.Set(new CollectionReadScope(collection.Resource,
                    grants.Ids(collection.Resource, write: false).Where(id => id != Guid.Empty).Distinct().ToArray()));
            return await next(invocation);
        });
        return group;
    }

    public static RouteHandlerBuilder RequireBankingResource(this RouteHandlerBuilder endpoint,
        BankingResource resource, string routeKey = "id", bool write = false) =>
        endpoint.WithMetadata(new ResourceRule(invocation =>
        [
            (resource, Guid.TryParse(invocation.HttpContext.Request.RouteValues[routeKey]?.ToString(), out var id)
                ? id : Guid.Empty, write)
        ]));

    public static RouteHandlerBuilder RequireOperationalWrite(this RouteHandlerBuilder endpoint, BankingResource resource) =>
        endpoint.RequireBankingResource(resource, write: true).WithMetadata(new OperationalWrite());

    public static RouteHandlerBuilder RequireBankingReferences<T>(this RouteHandlerBuilder endpoint,
        Func<T, (BankingResource Resource, Guid Id, bool Write)[]> references) where T : class =>
        endpoint.WithMetadata(new ResourceRule(invocation =>
            invocation.Arguments.OfType<T>().SingleOrDefault() is { } body
                ? references(body) : throw new ArgumentException("Missing banking command.")));

    // Reserved for operations that create an independent record with no existing resource reference.
    public static RouteHandlerBuilder CreatesIndependentBankingResource(this RouteHandlerBuilder endpoint) =>
        endpoint.WithMetadata(new ResourceRule(_ => [], IndependentCreation: true));

    public static RouteHandlerBuilder RequiresScopedBankingCollection(this RouteHandlerBuilder endpoint,
        BankingResource resource) => endpoint.WithMetadata(new CollectionReadRule(resource));

    public static IReadOnlyCollection<Guid> BankingCollectionReadIds(this HttpContext http, BankingResource resource) =>
        http.Features.Get<CollectionReadScope>() is { } scope && scope.Resource == resource ? scope.Ids : [];

    public static IReadOnlyCollection<Guid> BankingReadGrantIds(this HttpContext http, BankingResource resource) =>
        TryResolveGrants(http, out var grants) ? grants.Ids(resource, write: false) : [];

    public static bool HasBankingReadGrant(this HttpContext http, BankingResource resource, Guid id) =>
        id != Guid.Empty && TryResolveGrants(http, out var grants) && grants.Allows(resource, id, write: false);

    public static async Task<bool> CanReadBankingResourceAsync(this HttpContext http, BankingResource resource, Guid id) =>
        http.HasBankingReadGrant(resource, id) && (await http.RequestServices.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(http.User, "banking-reader")).Succeeded;

    private static bool TryResolveGrants(HttpContext http, out GrantScope grants)
    {
        grants = default;
        if (http.User.Identity is not ClaimsIdentity { IsAuthenticated: true } identity
            || identity.FindFirst("sub")?.Value is not { } subject || string.IsNullOrWhiteSpace(subject))
            return false;

        if (http.RequestServices.GetService<EnterpriseAccess>() is { } enterprise)
        {
            if (identity.FindFirst(EnterpriseAccess.VerifiedIdentity)?.Value != "human"
                || !Guid.TryParse(identity.FindFirst("tid")?.Value, out var tenant) || tenant != enterprise.TenantId
                || !Guid.TryParse(subject, out var id))
                return false;
            enterprise.Resources.TryGetValue(id, out var resource);
            // The existing Entra method-and-route allowlist still governs which operations can run.
            var write = http.GetEndpoint()?.Metadata.GetMetadata<OperationalWrite>() is not null
                ? enterprise.WriteResources.GetValueOrDefault(id) : resource;
            grants = new(resource, write);
            return true;
        }

        // Local Identity has no trusted banking tenant claim. Never select grants by request headers or tid.
        var configuration = http.RequestServices.GetRequiredService<IConfiguration>();
        var section = configuration.GetSection("BankingResources:Subjects").GetChildren()
            .SingleOrDefault(item => string.Equals(item.Key, subject, StringComparison.Ordinal));
        grants = new(section?.GetSection("Read").Get<EnterpriseResourceGrant>(),
            section?.GetSection("Write").Get<EnterpriseResourceGrant>(), http.Features.Get<ManagedResourceScope>());
        return true;
    }

    private sealed record ResourceRule(
        Func<EndpointFilterInvocationContext, (BankingResource Resource, Guid Id, bool Write)[]> Resolve, bool IndependentCreation = false);
    private sealed record CollectionReadRule(BankingResource Resource);
    private sealed record CollectionReadScope(BankingResource Resource, IReadOnlyCollection<Guid> Ids);

    private readonly record struct GrantScope(EnterpriseResourceGrant? Read, EnterpriseResourceGrant? Write, ManagedResourceScope? Managed = null)
    {
        public bool Allows(BankingResource resource, Guid id, bool write) => Ids(resource, write).Contains(id);

        public Guid[] Ids(BankingResource resource, bool write)
        {
            var grant = write ? Write : Read;
            var configured = (resource switch
            {
                BankingResource.Customers => grant?.Customers,
                BankingResource.Accounts => grant?.Accounts,
                BankingResource.Transactions => grant?.Transactions,
                BankingResource.FraudCases => grant?.FraudCases,
                BankingResource.CreditApplications => grant?.CreditApplications,
                BankingResource.ComplianceCases => grant?.ComplianceCases,
                BankingResource.FraudHistories => grant?.FraudHistories,
                _ => null
            }) ?? [];
            return Managed is null ? configured : configured.Concat(Managed.Grants
                .Where(item => item.Resource == resource && item.Write == write).Select(item => item.ResourceId)).Distinct().ToArray();
        }
    }
}
