using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.CreditAssessment.Infrastructure;

namespace BankSphere.CreditAssessment.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<CreditAssessmentDbContext>("credit", "credit-officer", BankingResource.CreditApplications,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.CreditApplications).ToArray(), window, now, ct));
}
