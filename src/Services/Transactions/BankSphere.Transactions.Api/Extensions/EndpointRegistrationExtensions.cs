using BankSphere.Transactions.Infrastructure;
using BankSphere.Transactions.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.Transactions.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Transactions.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("transactions", "banking-reader", new
        {
            transactionTypes = Values<TransactionType>(), directions = Values<TransactionDirection>(), statuses = Values<TransactionStatus>()
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var simulationGroup = app.MapGroup("").RequireBankingResources();
        simulationGroup.MapOperationalAudit<TransactionsDbContext>("transactions", "transaction", BankingResource.Transactions, "banking-reader");
        simulationGroup.MapIngestSimulation();
        var transactionsGroup = app.MapGroup("").RequireBankingResources();
        transactionsGroup.MapDashboard();
        transactionsGroup.MapMonitoring();
        transactionsGroup.MapGetTransactionById();
        transactionsGroup.MapListTransactions();
    }
}
