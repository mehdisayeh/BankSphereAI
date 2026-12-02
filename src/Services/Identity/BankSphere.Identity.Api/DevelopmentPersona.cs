using BankSphere.Identity.Infrastructure;
using BankSphere.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Identity.Api;

internal static class DevelopmentPersona
{
    internal static async Task RunAsync(WebApplication app)
    {
        var roles = app.Configuration["DevelopmentAccess:Persona"] switch
        {
            "BankingReader" or "ReadOnlyWithoutGrants" => new[] { "banking-reader" },
            "BankingOperator" => ["banking-reader", "banking-operator"],
            "FraudInvestigator" => ["banking-reader", "banking-operator"],
            "FraudReviewer" => ["banking-reader", "fraud-reviewer"],
            "CreditAnalyst" => ["banking-reader", "credit-officer"],
            "ComplianceOfficer" => ["banking-reader", "compliance-officer"],
            "TransactionSimulator" => ["banking-reader", "simulator"],
            _ => throw new InvalidOperationException("Select an existing development persona.")
        };
        var email = app.Configuration["DevelopmentAccess:Email"]?.Trim();
        if (string.IsNullOrEmpty(email))
            throw new InvalidOperationException("Select an existing development user by email.");

        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;
        var apply = app.Configuration.GetValue<bool>("DevelopmentAccess:ApplyRoles");
        var revoke = app.Configuration.GetValue<bool>("DevelopmentAccess:Revoke");
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await users.FindByEmailAsync(email);
        if (user is null || (!revoke && (!user.IsEnabled || !user.EmailConfirmed)))
            throw new InvalidOperationException("Select an existing enabled and confirmed development user to provision.");

        // Lock by the resolved subject so changes using differently cased email serialize.
        await database.AcquireLockAsync($"banksphere-development-persona:{user.Id:D}", cancellationToken);
        var current = await users.GetRolesAsync(user);
        if (!revoke && current.Except(roles, StringComparer.Ordinal).Any())
            throw new InvalidOperationException("The selected user has roles outside this persona. Use a separate development account.");
        var missing = roles.Except(current, StringComparer.Ordinal).ToArray();
        if (apply && !revoke && missing.Length > 0)
        {
            if (!(await users.AddToRolesAsync(user, missing)).Succeeded)
                throw new InvalidOperationException("Development persona role assignment failed.");
            await scope.ServiceProvider.GetRequiredService<IdentityService>().RevokeSessionsAsync(user.Id, null, cancellationToken);
            await scope.ServiceProvider.GetRequiredService<SecurityAuditWriter>()
                .WriteAsync(user.Id, "development.persona.granted", true, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        DevelopmentAccess.WriteResult(new { subject = user.Id, roles, missing });
    }
}
