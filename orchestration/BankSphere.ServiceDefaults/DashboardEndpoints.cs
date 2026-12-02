using System.Data.Common;
using BankSphere.Security;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BankSphere.ServiceDefaults;

public static class DashboardEndpoints
{
    public static RouteHandlerBuilder MapDashboardSection<TSource>(this RouteGroupBuilder group, string section, string policy,
        BankingResource resource, Func<TSource, HttpContext, DashboardWindow, DateTimeOffset, CancellationToken,
            Task<DashboardSection>> read) where TSource : notnull
    {
        return group.MapGet("/operations/dashboard/" + section, async (DateTimeOffset? fromUtc, DateTimeOffset? toUtc,
            string? interval, [Microsoft.AspNetCore.Mvc.FromServices] TSource source,
            HttpContext http, TimeProvider clock, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            var window = DashboardWindow.Parse(fromUtc, toUtc, interval, now);
            if (window is null)
                return Results.Problem(statusCode: 400, title: "dashboard.invalid_window");

            try { return Results.Ok(await read(source, http, window, now, ct)); }
            catch (Exception exception) when (exception is DbException or TimeoutException)
            {
                return Results.Problem(statusCode: 503, title: "dashboard.source_unavailable",
                    extensions: new Dictionary<string, object?> { ["source"] = section });
            }
        }).RequireAuthorization(policy).RequiresScopedBankingCollection(resource)
            .Produces<DashboardSection>().ProducesProblem(400).ProducesProblem(503);
    }
}
