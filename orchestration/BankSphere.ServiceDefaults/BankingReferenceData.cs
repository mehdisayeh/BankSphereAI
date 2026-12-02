using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BankSphere.ServiceDefaults;

public sealed record ReferenceValue(string Code, string Name, string? Type = null, string? Currency = null);
public sealed record BusinessCatalog(string Source, IReadOnlyList<ReferenceValue> Values);

public static class BankingReferenceData
{
    public static string[] Values<T>() where T : struct, Enum => Enum.GetNames<T>();

    public static BusinessCatalog Catalog(WebApplication app, string name, params ReferenceValue[] synthetic)
    {
        var configured = app.Configuration.GetSection($"BankingCatalogs:{name}").Get<ReferenceValue[]>();
        if (configured is { Length: > 0 })
        {
            foreach (var value in configured)
            {
                Guard.Text(value.Code, "Catalog code", name == "FraudCategories" ? 80 : 250);
                Guard.Text(value.Name, "Catalog name");
                if (value.Currency is not null) _ = new Currency(value.Currency);
            }
            if (configured.Select(value => value.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count() != configured.Length)
                throw new InvalidOperationException($"Duplicate codes in banking catalog {name}.");
            return new("configured", configured);
        }

        return app.Environment.IsDevelopment() && synthetic.Length > 0
            ? new("synthetic-development", synthetic)
            : new("unavailable", []);
    }

    public static void MapBankingReference(this WebApplication app, string service, string policy, object data) =>
        app.MapGet($"/reference-data/{service}", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(data);
        }).RequireAuthorization(policy);
}
