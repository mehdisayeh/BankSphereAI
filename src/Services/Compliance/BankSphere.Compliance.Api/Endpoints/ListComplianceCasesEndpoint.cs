using BankSphere.Compliance.Application;
using BankSphere.Compliance.Domain;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Mvc;

namespace BankSphere.Compliance.Api.Endpoints;

public static class ListComplianceCasesEndpoint
{
    public static void MapListComplianceCases(this RouteGroupBuilder group)
    {
        Protect(group.MapGet("/compliance-cases", async ([AsParameters] ComplianceDirectoryParameters query,
            HttpContext http, ListComplianceCasesHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), null, ct))));

        Protect(group.MapGet("/customers/{customerId:guid}/compliance-cases", async (Guid customerId,
            [AsParameters] ComplianceDirectoryParameters query, HttpContext http, ListComplianceCasesHandler handler,
            CancellationToken ct) =>
            Results.Ok(await handler.Handle(query.ToQuery(), ReadableIds(http), customerId, ct))))
            .RequireBankingResource(BankingResource.Customers, "customerId");
    }

    private static RouteHandlerBuilder Protect(RouteHandlerBuilder endpoint) => endpoint.RequireAuthorization("compliance-officer")
        .RequiresScopedBankingCollection(BankingResource.ComplianceCases)
        .Produces<Page<ComplianceCaseSummary>>()
        .ProducesProblem(StatusCodes.Status400BadRequest);

    private static IReadOnlyCollection<Guid> ReadableIds(HttpContext http) =>
        http.BankingCollectionReadIds(BankingResource.ComplianceCases);

    public sealed record ComplianceDirectoryParameters(string? Search = null, [FromQuery] Guid? CustomerId = null,
        ComplianceCaseType? Type = null, ComplianceStatus? Status = null, string? Jurisdiction = null,
        RiskClassification? Risk = null, DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null,
        DateTimeOffset? DueFromUtc = null, DateTimeOffset? DueToUtc = null, string? ComplianceOfficerId = null,
        int PageNumber = 1, int PageSize = 25, string Sort = "date", bool Descending = true)
    {
        public ListComplianceCasesQuery ToQuery() => new(Search, CustomerId, Type, Status, Jurisdiction, Risk,
            FromUtc, ToUtc, DueFromUtc, DueToUtc, ComplianceOfficerId, PageNumber, PageSize, Sort, Descending);
    }
}
