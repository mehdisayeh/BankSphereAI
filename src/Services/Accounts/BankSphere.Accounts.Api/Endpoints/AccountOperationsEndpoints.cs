using BankSphere.Accounts.Application;
using BankSphere.Accounts.Domain;
using BankSphere.Security;
using BankSphere.ServiceDefaults;

namespace BankSphere.Accounts.Api.Endpoints;

public static class AccountOperationsEndpoints
{
    public static void MapAccountOperations(this RouteGroupBuilder group)
    {
        group.MapGet("/accounts/{id:guid}/balance", async (Guid id, GetAccountByIdHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Balance(id, ct))).RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.Accounts);
        group.MapGet("/accounts/{id:guid}/lifecycle-history", async (Guid id, GetAccountByIdHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.History(id, ct))).RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.Accounts);

        Map("activation", AccountAction.Activate, "banking-operator");
        Map("suspension", AccountAction.Suspend, "banking-operator");
        Map("freeze", AccountAction.Freeze, "compliance-officer");
        Map("unfreeze", AccountAction.Unfreeze, "compliance-officer");
        Map("closure", AccountAction.Close, "banking-operator");
        Map("restrictions", AccountAction.AddRestriction, "compliance-officer");
        Map("restriction-removal", AccountAction.RemoveRestriction, "compliance-officer");

        void Map(string actionPath, AccountAction action, string policy) =>
            group.MapPost($"/accounts/{{id:guid}}/{actionPath}", async (Guid id, ChangeAccountLifecycle command,
                ChangeAccountLifecycleHandler handler, HttpContext http, CancellationToken ct) =>
            {
                var updated = await handler.Handle(id, action, command, http.User.BankingActor(), ct);
                return await CanReadAsync(http, id) ? Results.Ok(updated) : Results.Ok(new AccountLifecycleUpdated(updated.Id, updated.Version));
            })
                .RequireAuthorization(policy).RequireOperationalWrite(BankingResource.Accounts)
                .ReconcileBankingMutation<ChangeAccountLifecycle>(canRead: CanReadAsync,
                    responseRequiresRead: response => response is IValueHttpResult { Value: AccountDetails });

        static Task<bool> CanReadAsync(HttpContext http, Guid id) =>
            http.CanReadBankingResourceAsync(BankingResource.Accounts, id);
    }
}

internal sealed class ConfiguredAccountActivationEvidence(IConfiguration configuration) : IAccountActivationEvidence
{
    public AccountEligibility? Find(Guid accountId, Guid customerId)
    {
        var entry = configuration.GetSection($"AccountActivationEvidence:{accountId:D}");
        return entry.GetValue<Guid>("CustomerId") == customerId ? entry.GetSection("Eligibility").Get<AccountEligibility>() : null;
    }
}
