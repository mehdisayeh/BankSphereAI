using BankSphere.CreditAssessment.Application;
using BankSphere.CreditAssessment.Domain;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace BankSphere.CreditAssessment.Api.Endpoints;

public static class ListCreditApplicationsEndpoint
{
    public static void MapListCreditApplications(this RouteGroupBuilder group)
    {
        Protect(group.MapGet("/credit-applications", async ([AsParameters] CreditDirectoryParameters query,
            HttpContext http, ListCreditApplicationsHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), null, ct))));

        Protect(group.MapGet("/customers/{customerId:guid}/credit-applications", async (Guid customerId,
            [AsParameters] CreditDirectoryParameters query, HttpContext http, ListCreditApplicationsHandler handler,
            CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), customerId, ct))))
            .RequireBankingResource(BankingResource.Customers, "customerId");
    }

    private static RouteHandlerBuilder Protect(RouteHandlerBuilder endpoint) => endpoint.RequireAuthorization("banking-reader")
        .RequiresScopedBankingCollection(BankingResource.CreditApplications)
        .Produces<Page<CreditApplicationSummary>>()
        .ProducesProblem(StatusCodes.Status400BadRequest);

    private static IReadOnlyCollection<Guid> ReadableIds(HttpContext http) =>
        http.BankingCollectionReadIds(BankingResource.CreditApplications);

    public sealed record CreditDirectoryParameters(string? Search = null, [FromQuery] Guid? CustomerId = null,
        CreditApplicationStatus? Status = null, string? LoanProductId = null, string? LoanPurpose = null,
        decimal? MinAmount = null, decimal? MaxAmount = null, string? Currency = null, DateTimeOffset? FromUtc = null,
        DateTimeOffset? ToUtc = null, string? AssignedCreditOfficerId = null, int PageNumber = 1, int PageSize = 25,
        string Sort = "date", bool Descending = true)
    {
        public ListCreditApplicationsQuery ToQuery() => new(Search, CustomerId, Status, LoanProductId, LoanPurpose,
            MinAmount, MaxAmount, Currency, FromUtc, ToUtc, AssignedCreditOfficerId, PageNumber, PageSize, Sort, Descending);
    }
}
