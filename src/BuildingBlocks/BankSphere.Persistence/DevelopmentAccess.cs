using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BankSphere.Persistence;

public static class DevelopmentAccess
{
    public const string CatalogCommand = "--development-access-catalog";
    public const string IdentityCommand = "--development-access-identity";

    public static void RequireLocalDatabase(IHostEnvironment environment, IConfiguration configuration, string database)
    {
        var connection = new SqlConnectionStringBuilder(configuration.GetConnectionString("Banking"));
        var address = connection.DataSource.Split(',', 2)[0];
        if (!environment.IsDevelopment() ||
            Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") != Environments.Development ||
            Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") != Environments.Development ||
            !configuration.GetValue<bool>("DevelopmentAccess:Enabled") ||
            (configuration["Authentication:Mode"] ?? "BankSphere") != "BankSphere" ||
            connection.InitialCatalog != database ||
            address is not ("localhost" or "127.0.0.1" or @"(local)\SQLEXPRESS" or @".\SQLEXPRESS") ||
            connection.AttachDBFilename.Length != 0 || connection.FailoverPartner.Length != 0)
            throw new InvalidOperationException("Development access requires explicit Development opt-in and the service's local development database.");
    }

    public static async Task ExportAsync<TContext>(IHost host, Func<TContext, IQueryable<DevelopmentResource>> query)
        where TContext : DbContext
    {
        await using var scope = host.Services.CreateAsyncScope();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var records = await query(scope.ServiceProvider.GetRequiredService<TContext>()).ToArrayAsync(timeout.Token);
        WriteResult(records.OrderBy(record => record.Id).ToArray());
    }

    public static void WriteResult<T>(T result) =>
        Console.WriteLine("DEVELOPMENT_ACCESS_RESULT " + JsonSerializer.Serialize(result));

    public static Guid[] FixtureIds(Func<int, Guid> id, int count) =>
        Enumerable.Range(0, count).Select(id).ToArray();
}

public sealed record DevelopmentResource(Guid Id, Guid? CustomerId, Guid? AccountId, Guid? TransactionId);
