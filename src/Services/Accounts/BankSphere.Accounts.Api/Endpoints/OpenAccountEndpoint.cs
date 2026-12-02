using BankSphere.ServiceDefaults;
using BankSphere.Accounts.Application;
using BankSphere.Security;

namespace BankSphere.Accounts.Api.Endpoints;

public static class OpenAccountEndpoint
{
    public static void MapOpenAccount(this RouteGroupBuilder group)
    {
        group.MapPost("/accounts", async (OpenAccount command, OpenAccountHandler handler, HttpContext http, CancellationToken ct) =>
        {
            var value = await handler.Handle(command, http.User.BankingActor(), ct); return Results.Created($"/accounts/{value.Id}", value);
        }).RequireAuthorization("banking-operator")
            .RequireBankingReferences<OpenAccount>(command => [(BankingResource.Customers, command.CustomerId, true)])
            .ReconcileBankingMutation<OpenAccount>(command => command.CustomerId,
                (http, id) => http.CanReadBankingResourceAsync(BankingResource.Customers, id));
    }
}
