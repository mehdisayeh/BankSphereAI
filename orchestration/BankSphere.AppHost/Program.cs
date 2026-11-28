using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var sqlPassword = builder.AddParameter("sql-password", secret: true);
var rabbitPassword = builder.AddParameter("rabbitmq-password", secret: true);
var rabbitUser = builder.AddParameter("rabbitmq-username", value: "banksphere", publishValueAsDefault: true);
var sql = builder.AddSqlServer("sql", sqlPassword).WithImageTag("2022-latest").WithDataVolume();
var rabbit = builder.AddRabbitMQ("rabbitmq", userName: rabbitUser, password: rabbitPassword)
    .WithImageTag("4.2-management").WithDataVolume().WithManagementPlugin();
var redis = builder.AddRedis("redis").WithImageTag("8.2");

var identity = AddApi<Projects.BankSphere_Identity_Api>("banksphere-identity-api", httpsPort: 7100)
    .WithBankingDatabase(sql.AddDatabase("identity-db", "BankSphere_Identity"))
    .WithHttpHealthCheck("/health/ready");

AddApi<Projects.BankSphere_AI_Api>("banksphere-ai-api")
    .WithHttpHealthCheck("/health/ready");

var customers = AddApi<Projects.BankSphere_Customers_Api>("banksphere-customers-api")
    .WithBankingDatabase(sql.AddDatabase("customers-db", "BankSphere_Customers"), seed: builder.Environment.IsDevelopment())
    .WithHttpHealthCheck("/health/ready");

var accounts = AddApi<Projects.BankSphere_Accounts_Api>("banksphere-accounts-api")
    .WithBankingDatabase(sql.AddDatabase("accounts-db", "BankSphere_Accounts"), seed: builder.Environment.IsDevelopment())
    .WithReference(customers)
    .WithEnvironment("Services__Customers", "http://banksphere-customers-api")
    .WaitFor(customers)
    .WithHttpHealthCheck("/health/ready");

var transactions = AddApi<Projects.BankSphere_Transactions_Api>("banksphere-transactions-api")
    .WithBankingDatabase(sql.AddDatabase("transactions-db", "BankSphere_Transactions"), seed: builder.Environment.IsDevelopment())
    .WithReference(rabbit).WaitFor(rabbit)
    .WithReference(accounts)
    .WithEnvironment("Services__Accounts", "http://banksphere-accounts-api")
    .WaitFor(accounts)
    .WithHttpHealthCheck("/health/ready");

builder.AddProject<Projects.BankSphere_TransactionMonitoring_Worker>("banksphere-transactionmonitoring", launchProfileName: null)
    .WithHttpEndpoint()
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithBankingDatabase(sql.AddDatabase("monitoring-db", "BankSphere_Monitoring"))
    .WithReference(rabbit).WaitFor(rabbit)
    .WithReference(redis).WaitFor(redis)
    .WithHttpHealthCheck("/health/ready");

var fraud = AddApi<Projects.BankSphere_FraudInvestigation_Api>("banksphere-fraudinvestigation-api")
    .WithBankingDatabase(sql.AddDatabase("fraud-db", "BankSphere_FraudInvestigation"))
    .WithReference(rabbit).WaitFor(rabbit)
    .WithReference(transactions)
    .WithEnvironment("Services__Transactions", "http://banksphere-transactions-api")
    .WithHttpHealthCheck("/health/ready");

var compliance = AddApi<Projects.BankSphere_Compliance_Api>("banksphere-compliance-api")
    .WithBankingDatabase(sql.AddDatabase("compliance-db", "BankSphere_Compliance"))
    .WithHttpHealthCheck("/health/ready");

var credit = AddApi<Projects.BankSphere_CreditAssessment_Api>("banksphere-creditassessment-api")
    .WithBankingDatabase(sql.AddDatabase("credit-db", "BankSphere_CreditAssessment"))
    .WithReference(customers)
    .WithEnvironment("Services__Customers", "http://banksphere-customers-api")
    .WithHttpHealthCheck("/health/ready");

foreach (var service in new[] { customers, accounts, transactions, fraud, compliance, credit })
{
    service.WithEnvironment("Authentication__Authority", identity.GetEndpoint("https"))
        .WithReference(identity)
        .WaitFor(identity);
}

// Development uses generated token certificates; production keeps its required external configuration.
identity.WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName);

builder.AddProject<Projects.BankSphere_McpServer>("banksphere-mcpserver", launchProfileName: null)
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/health/ready");

builder.AddProject<Projects.BankSphere_A2AHost>("banksphere-a2ahost", launchProfileName: null)
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/health/ready");

builder.AddProject<Projects.BankSphere_Gateway>("banksphere-gateway", launchProfileName: null)
    .WithHttpEndpoint()
    .WithHttpHealthCheck("/health/ready");

await builder.Build().RunAsync();

IResourceBuilder<ProjectResource> AddApi<TProject>(string name, int? httpsPort = null)
    where TProject : IProjectMetadata, new()
{
    var project = builder.AddProject<TProject>(name, launchProfileName: null);
    if (httpsPort is int port)
    {
        project.WithHttpsEndpoint(port: port);
    }
    else
    {
        project.WithHttpEndpoint();
    }

    if (builder.Environment.IsDevelopment())
    {
        var endpoint = project.GetEndpoint(httpsPort.HasValue ? "https" : "http");
        project.WithEnvironment("ASPNETCORE_ENVIRONMENT", Environments.Development)
            .WithEnvironment("DOTNET_ENVIRONMENT", Environments.Development)
            .WithUrl($"{endpoint}/swagger", "Swagger");
    }

    return project;
}

internal static class BankingDatabaseResources
{
    public static IResourceBuilder<ProjectResource> WithBankingDatabase(this IResourceBuilder<ProjectResource> project,
        IResourceBuilder<SqlServerDatabaseResource> database, bool seed = false)
    {
        project.WithReference(database, connectionName: "Banking").WaitFor(database)
            .WithEnvironment("Database__MigrateOnStartup", "true");
        if (seed) project.WithEnvironment("Database__SeedSynthetic", "true");
        return project;
    }
}
