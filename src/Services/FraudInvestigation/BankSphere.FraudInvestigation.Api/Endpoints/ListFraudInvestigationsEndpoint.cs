using BankSphere.FraudInvestigation.Application;
using BankSphere.FraudInvestigation.Domain;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class ListFraudInvestigationsEndpoint
{
    public static void MapListFraudInvestigations(this RouteGroupBuilder group)
    {
        Protect(group.MapGet("/investigations", async ([AsParameters] InvestigationDirectoryParameters query,
            HttpContext http, ListFraudInvestigationsHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), null, ct))));

        Protect(group.MapGet("/transactions/{transactionId:guid}/investigations", async (Guid transactionId,
            [AsParameters] InvestigationDirectoryParameters query, HttpContext http, ListFraudInvestigationsHandler handler,
            CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), transactionId, ct))))
            .RequireBankingResource(BankingResource.Transactions, "transactionId");
    }

    private static RouteHandlerBuilder Protect(RouteHandlerBuilder endpoint) => endpoint.RequireAuthorization("banking-reader")
        .RequiresScopedBankingCollection(BankingResource.FraudCases)
        .Produces<Page<FraudInvestigationSummary>>()
        .ProducesProblem(StatusCodes.Status400BadRequest);

    private static IReadOnlyCollection<Guid> ReadableIds(HttpContext http) =>
        http.BankingCollectionReadIds(BankingResource.FraudCases);

    public sealed record InvestigationDirectoryParameters(string? Search = null, [FromQuery] Guid? CustomerId = null,
        [FromQuery] Guid? AccountId = null, [FromQuery] Guid? TransactionId = null, InvestigationStatus? Status = null,
        FraudSeverity? Severity = null, int? Priority = null, string? CaseType = null, string? DetectionSource = null,
        string? RiskLevel = null, DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null,
        string? AssignedInvestigatorId = null, string? ReviewerId = null, int PageNumber = 1, int PageSize = 25,
        string Sort = "date", bool Descending = true)
    {
        public ListFraudInvestigationsQuery ToQuery() => new(Search, CustomerId, AccountId, TransactionId, Status,
            Severity, Priority, CaseType, DetectionSource, RiskLevel, FromUtc, ToUtc, AssignedInvestigatorId,
            ReviewerId, PageNumber, PageSize, Sort, Descending);
    }
}
