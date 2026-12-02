using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.Customers.Infrastructure;

namespace BankSphere.Customers.Api.Endpoints;

internal static class DashboardEndpoint
{
    public static void MapDashboard(this RouteGroupBuilder group) =>
        group.MapDashboardSection<CustomersDbContext>("customers", "banking-reader", BankingResource.Customers,
            (database, http, window, now, ct) => DashboardQuery.ReadAsync(database,
                http.BankingCollectionReadIds(BankingResource.Customers).ToArray(), window, now, ct));
}
