using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Data.SqlClient;

namespace BankSphere.ServiceDefaults;

internal static class EnterpriseSecurityRegistration
{
    public static void AddEnterpriseSecurity(this WebApplicationBuilder builder)
    {
        if (builder.Configuration["Security:KeyVaultUri"] is { Length: > 0 } address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var vault) || vault.Scheme != "https" || vault.AbsolutePath != "/"
                || vault.Query.Length != 0 || vault.UserInfo.Length != 0 || vault.Fragment.Length != 0
                || !vault.Host.EndsWith(".vault.azure.net", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid Azure Key Vault endpoint.");
            var client = builder.Configuration["Security:ManagedIdentityClientId"];
            if (!string.IsNullOrWhiteSpace(client) && !Guid.TryParse(client, out _))
                throw new InvalidOperationException("Invalid Key Vault workload identity.");
            TokenCredential credential = builder.Environment.IsDevelopment() ? new AzureCliCredential()
                : new ManagedIdentityCredential(string.IsNullOrEmpty(client) ? ManagedIdentityId.SystemAssigned
                    : ManagedIdentityId.FromUserAssignedClientId(client));
            builder.Configuration.AddAzureKeyVault(vault, credential);
        }

        var connection = builder.Configuration.GetConnectionString("security-audit");
        var key = BankingMcpProof.ReadKey(builder.Configuration["Security:AuditKey"]);
        var required = !builder.Environment.IsDevelopment()
            && string.Equals(builder.Configuration["Authentication:Mode"], "Entra", StringComparison.Ordinal);
        if (connection is null && key is null && !required)
            return;
        if (string.IsNullOrWhiteSpace(connection) || key is null)
            throw new InvalidOperationException("Security audit storage and a dedicated signing key are required.");
        var sql = new SqlConnectionStringBuilder(connection);
        if (!builder.Environment.IsDevelopment() && (sql.Encrypt == SqlConnectionEncryptOption.Optional || sql.TrustServerCertificate))
            throw new InvalidOperationException("Security audit requires verified SQL TLS.");

        builder.Services.AddSingleton<IAppendOnlySecurityAudit>(_ => new SqlSecurityAudit(sql.ConnectionString, key,
            builder.Environment.ApplicationName));
    }
}
