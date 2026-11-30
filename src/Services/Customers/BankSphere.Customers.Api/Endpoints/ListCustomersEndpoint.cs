using BankSphere.Customers.Application;
using BankSphere.Security;
using BankSphere.SharedKernel;

namespace BankSphere.Customers.Api.Endpoints;

public static class ListCustomersEndpoint
{
    public static void MapListCustomers(this RouteGroupBuilder group)
    {
        group.MapGet("/customers", async ([AsParameters] ListCustomersQuery query, HttpContext http,
            ListCustomersHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query, http.BankingCollectionReadIds(BankingResource.Customers), ct)))
            .RequireAuthorization("banking-reader")
            .RequiresScopedBankingCollection(BankingResource.Customers)
            .Produces<Page<CustomerSummary>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
    }
}
