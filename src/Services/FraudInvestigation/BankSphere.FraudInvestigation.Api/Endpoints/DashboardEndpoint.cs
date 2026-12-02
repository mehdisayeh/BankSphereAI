using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.FraudInvestigation.Infrastructure;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<FraudInvestigationDbContext>("fraud", "fraud-reviewer", BankingResource.FraudCases,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.FraudCases).ToArray(), window, now, ct))
            .RequireAuthorization("banking-reader");
}
