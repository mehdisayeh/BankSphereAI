using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.Accounts.Infrastructure;

namespace BankSphere.Accounts.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<AccountsDbContext>("accounts", "banking-reader", BankingResource.Accounts,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.Accounts).ToArray(), window, now, ct));
}
