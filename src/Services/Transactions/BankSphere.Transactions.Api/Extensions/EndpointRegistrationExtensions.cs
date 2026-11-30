using BankSphere.Transactions.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Transactions.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var simulationGroup = app.MapGroup("").RequireBankingResources();
        simulationGroup.MapIngestSimulation();
        var transactionsGroup = app.MapGroup("").RequireBankingResources();
        transactionsGroup.MapGetTransactionById();
        var accountsGroup = app.MapGroup("").RequireBankingResources();
        accountsGroup.MapGetTransactionsByAccount();
    }
}
