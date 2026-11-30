using BankSphere.Customers.Application;
using BankSphere.Security;

namespace BankSphere.Customers.Api.Endpoints;

public static class GetCustomerByIdEndpoint
{
    public static void MapGetCustomerById(this RouteGroupBuilder group)
    {
        group.MapGet("/customers/{id:guid}", async (Guid id, GetCustomerByIdHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(id, ct))).RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.Customers);
        group.MapGet("/customers/{id:guid}/fraud-risk", async (Guid id, GetCustomerByIdHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.GetFraudRiskAsync(id, ct))).RequireAuthorization("banking-reader", "fraud-reviewer")
            .RequireBankingResource(BankingResource.Customers);
    }
}
