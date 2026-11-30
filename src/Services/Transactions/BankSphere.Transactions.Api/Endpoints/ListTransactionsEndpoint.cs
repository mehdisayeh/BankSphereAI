using BankSphere.Transactions.Domain;
using Microsoft.AspNetCore.Mvc;
using BankSphere.Security;
using BankSphere.SharedKernel;
using BankSphere.Transactions.Application;

namespace BankSphere.Transactions.Api.Endpoints;

public static class ListTransactionsEndpoint
{
    public static void MapListTransactions(this RouteGroupBuilder group)
    {
        Protect<TransactionSummary>(group.MapGet("/transactions", async ([AsParameters] TransactionDirectoryParameters query,
            HttpContext http, ListTransactionsHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), null, ct))));

        Protect<TransactionSummary>(group.MapGet("/customers/{customerId:guid}/transactions", async (Guid customerId,
            [AsParameters] TransactionDirectoryParameters query, HttpContext http, ListTransactionsHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), customerId, ct))))
            .RequireBankingResource(BankingResource.Customers, "customerId");

        Protect<TransactionDetails>(group.MapGet("/accounts/{accountId:guid}/transactions", async (Guid accountId,
            [AsParameters] TransactionDirectoryParameters query, HttpContext http, ListTransactionsHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.ByAccountAsync(query.ToQuery(), ReadableIds(http), accountId, ct))))
            .RequireBankingResource(BankingResource.Accounts, "accountId");
    }

    private static RouteHandlerBuilder Protect<T>(RouteHandlerBuilder endpoint) => endpoint.RequireAuthorization("banking-reader")
        .RequiresScopedBankingCollection(BankingResource.Transactions)
        .Produces<Page<T>>()
        .ProducesProblem(StatusCodes.Status400BadRequest);

    public sealed record TransactionDirectoryParameters(string? Search = null,
        [FromQuery] Guid? AccountId = null, [FromQuery] Guid? CustomerId = null,
        TransactionType? Type = null, TransactionDirection? Direction = null, TransactionStatus? Status = null,
        string? Currency = null, decimal? MinAmount = null, decimal? MaxAmount = null, DateTimeOffset? FromUtc = null,
        DateTimeOffset? ToUtc = null, int PageNumber = 1, int PageSize = 25, string Sort = "date", bool Descending = true)
    {
        public ListTransactionsQuery ToQuery() => new(Search, AccountId, CustomerId, Type, Direction, Status, Currency,
            MinAmount, MaxAmount, FromUtc, ToUtc, PageNumber, PageSize, Sort, Descending);
    }

    private static IReadOnlyCollection<Guid> ReadableIds(HttpContext http) =>
        http.BankingCollectionReadIds(BankingResource.Transactions);
}
