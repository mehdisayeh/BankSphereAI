using BankSphere.ServiceDefaults;
using BankSphere.CreditAssessment.Application;
using BankSphere.Security;

namespace BankSphere.CreditAssessment.Api.Endpoints;

public static class GetCreditApplicationStatusEndpoint
{
    public static void MapGetCreditApplicationStatus(this RouteGroupBuilder group)
    {
        group.MapGet("/credit-applications/{id:guid}/status", async (Guid id, GetCreditApplicationStatusHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(id, ct))).RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.CreditApplications);
        group.MapGet("/credit-applications/{id:guid}/mcp-summary", async (Guid id, HttpContext http, IConfiguration settings,
            GetCreditApplicationStatusHandler handler, CancellationToken ct) =>
        {
            if (!BankingMcpScope.Allows(http.User, settings, "CreditApplications", id))
                return Results.Forbid();
            var item = await handler.Handle(id, ct);
            return Results.Ok(new { item.Id, item.CustomerId, Status = item.Status.ToString(), item.RequestedAmount, item.Currency, item.TermMonths });
        }).RequireAuthorization("banking-reader", "credit-officer")
            .RequireBankingResource(BankingResource.CreditApplications);
    }
}
