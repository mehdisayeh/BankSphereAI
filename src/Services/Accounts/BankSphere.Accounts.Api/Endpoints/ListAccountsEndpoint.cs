using BankSphere.Accounts.Application;
using BankSphere.Security;
using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Api.Endpoints;

public static class ListAccountsEndpoint
{
    public static void MapListAccounts(this RouteGroupBuilder group)
    {
        Protect(group.MapGet("/accounts", ([AsParameters] ListAccountsQuery query, HttpContext http,
            ListAccountsHandler handler, CancellationToken ct) => ListAsync(query, http, handler, null, ct)));

        Protect(group.MapGet("/customers/{customerId:guid}/accounts", (Guid customerId, [AsParameters] ListAccountsQuery query,
            HttpContext http, ListAccountsHandler handler, CancellationToken ct) => ListAsync(query, http, handler, customerId, ct)))
            .RequireBankingResource(BankingResource.Customers, "customerId");
    }

    private static RouteHandlerBuilder Protect(RouteHandlerBuilder route) => route.RequireAuthorization("banking-reader")
        .RequiresScopedBankingCollection(BankingResource.Accounts)
        .Produces<Page<AccountSummary>>()
        .ProducesProblem(StatusCodes.Status400BadRequest);

    private static async Task<IResult> ListAsync(ListAccountsQuery query, HttpContext http, ListAccountsHandler handler,
        Guid? customerId, CancellationToken ct) =>
        await handler.Handle(query, http.BankingCollectionReadIds(BankingResource.Accounts), customerId, ct) is { } page
            ? Results.Ok(page) : Results.NotFound();
}
