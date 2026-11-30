using BankSphere.Transactions.Application;

namespace BankSphere.Transactions.Api.Endpoints;

public static class GetTransactionByIdEndpoint
{
    public static void MapGetTransactionById(this RouteGroupBuilder group)
    {
        group.MapGet("/transactions/{id:guid}", async (Guid id, GetTransactionByIdHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(id, ct))).RequireAuthorization("banking-reader");
        group.MapGet("/transactions/{id:guid}/fraud-history", async (Guid id, IFraudTransactionHistory history, CancellationToken ct) =>
            await history.GetAsync(id, ct) is { } result ? Results.Ok(result) : Results.NotFound())
            .RequireAuthorization("banking-reader", "fraud-reviewer");
    }
}
