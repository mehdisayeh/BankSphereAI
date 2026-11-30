using BankSphere.FraudInvestigation.Application;
using BankSphere.ServiceDefaults;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class GetFraudInvestigationEndpoint
{
    public static void MapGetFraudInvestigation(this RouteGroupBuilder group)
    {
        group.MapGet("/investigations/{id:guid}", async (Guid id, GetFraudInvestigationHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(id, ct))).RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.FraudCases);
        group.MapGet("/investigations/{id:guid}/analysis-evidence", async (Guid id, GetFraudInvestigationHandler handler, CancellationToken ct) =>
            Results.Ok(await handler.GetAnalysisEvidenceAsync(id, ct))).RequireAuthorization("banking-reader", "fraud-reviewer")
            .RequireBankingResource(BankingResource.FraudCases);
        group.MapGet("/investigations/{id:guid}/mcp-evidence", async (Guid id, HttpContext http, IConfiguration settings,
            GetFraudInvestigationHandler handler, CancellationToken ct) =>
            BankingMcpScope.Allows(http.User, settings, "Cases", id)
                ? Results.Ok(await handler.GetAnalysisEvidenceAsync(id, ct)) : Results.Forbid())
            .RequireAuthorization("banking-reader", "fraud-reviewer")
            .RequireBankingResource(BankingResource.FraudCases);
        group.MapGet("/investigations/{id:guid}/analysis-status", async (Guid id, HttpContext http, IConfiguration settings,
            GetFraudInvestigationHandler handler, CancellationToken ct) =>
            BankingMcpScope.Allows(http.User, settings, "Cases", id)
                ? Results.Ok(await handler.GetAnalysisStatusAsync(id, ct)) : Results.Forbid())
            .RequireAuthorization("banking-reader", "fraud-reviewer")
            .RequireBankingResource(BankingResource.FraudCases);
    }
}
