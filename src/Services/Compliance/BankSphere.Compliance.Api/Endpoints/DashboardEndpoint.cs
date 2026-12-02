using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.Compliance.Infrastructure;

namespace BankSphere.Compliance.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<ComplianceDbContext>("compliance", "compliance-officer", BankingResource.ComplianceCases,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.ComplianceCases).ToArray(), window, now, ct));
}
