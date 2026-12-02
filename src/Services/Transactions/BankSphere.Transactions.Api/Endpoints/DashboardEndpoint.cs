using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.Transactions.Infrastructure;

namespace BankSphere.Transactions.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<TransactionsDbContext>("transactions", "banking-reader", BankingResource.Transactions,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.Transactions).ToArray(), window, now, ct));
}
