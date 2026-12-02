using BankSphere.Accounts.Infrastructure;
using BankSphere.Accounts.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.Accounts.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Accounts.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("accounts", "banking-reader", new
        {
            accountTypes = Values<AccountType>(), accountStatuses = Values<AccountStatus>(), ownershipTypes = Values<OwnershipType>(),
            currencies = Currency.Supported.Select(currency => new { currency.Code, currency.FractionDigits }).ToArray(),
            products = Catalog(app, "AccountProducts", new("DEMO-CURRENT", "Synthetic current", nameof(AccountType.Current), "EUR"),
                new("DEMO-SAVINGS", "Synthetic savings", nameof(AccountType.Savings), "EUR")),
            branches = Catalog(app, "Branches", new ReferenceValue("DEMO", "Synthetic branch"))
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var accountsGroup = app.MapGroup("").RequireBankingResources();
        accountsGroup.MapOperationalAudit<AccountsDbContext>("accounts", "account", BankingResource.Accounts, "banking-reader");
        accountsGroup.MapDashboard();
        accountsGroup.MapOpenAccount();
        accountsGroup.MapListAccounts();
        accountsGroup.MapGetAccountById();
        accountsGroup.MapAccountOperations();
    }
}
