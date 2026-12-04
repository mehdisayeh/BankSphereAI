using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var developmentAccess = builder.Configuration.GetValue<bool>("DevelopmentAccess:Enabled");
var demoActivityDate = builder.Environment.IsDevelopment() ? builder.Configuration["Database:DemoActivityDate"] : null;
if (developmentAccess && (!builder.Environment.IsDevelopment() ||
    (builder.Configuration["Authentication:Mode"] ?? "BankSphere") != "BankSphere"))
    throw new InvalidOperationException("Development grants require Development and BankSphere authentication.");
var sqlPassword = builder.AddParameter("sql-password", secret: true);
var rabbitPassword = builder.AddParameter("rabbitmq-password", secret: true);
var rabbitUser = builder.AddParameter("rabbitmq-username", value: "banksphere", publishValueAsDefault: true);
var sql = builder.AddSqlServer("sql", sqlPassword).WithImageTag("2022-latest").WithDataVolume();
var rabbit = builder.AddRabbitMQ("rabbitmq", userName: rabbitUser, password: rabbitPassword)
    .WithImageTag("4.2-management").WithDataVolume().WithManagementPlugin();
var redis = builder.AddRedis("redis").WithImageTag("8.2");

var agentState = sql.AddDatabase("ai-state", "BankSphere_AI_State");

var qdrantImageTag = builder.Environment.IsDevelopment() ? builder.Configuration["Qdrant:ImageTag"] : null;
var qdrant = builder.AddQdrant("policy-vectors").WithImageTag(qdrantImageTag ?? "v1.19.2").WithDataVolume();

var identity = AddApi<Projects.BankSphere_Identity_Api>("banksphere-identity-api", httpsPort: 7100)
    .WithBankingDatabase(sql.AddDatabase("identity-db", "BankSphere_Identity"))
    .WithHttpHealthCheck("/health/ready");
var identityEndpoint = identity.GetEndpoint("https");
var publicIssuer = builder.Configuration["Authentication:Authority"];
var workspaceDirectory = builder.Configuration["Gateway:WorkspaceDirectory"];
var browserHarness = builder.Configuration.GetValue<bool>("Gateway:EnableBrowserAuthHarness");
if (browserHarness && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("The browser authentication harness is development-only.");
var browserPort = browserHarness ? builder.Configuration.GetValue("Gateway:BrowserAuthHarnessPort", 7143) : (int?)null;
if (browserPort is { } port)
{
    var browserOrigin = $"https://localhost:{port}";
    if (publicIssuer is { Length: > 0 } && publicIssuer != browserOrigin + "/")
        throw new InvalidOperationException("The browser harness requires the Gateway HTTPS origin as its issuer.");
    publicIssuer = browserOrigin + "/";
    identity.WithEnvironment("Identity__Clients__BrowserHarness__ClientId",
        string.IsNullOrWhiteSpace(workspaceDirectory) ? "banksphere-browser-harness" : "banksphere-workspace")
        .WithEnvironment("Identity__Clients__BrowserHarness__RedirectUris__0", browserOrigin + "/app/auth/callback");
}
if (!string.IsNullOrWhiteSpace(publicIssuer))
    identity.WithEnvironment("Authentication__Authority", publicIssuer);
foreach (var setting in builder.Configuration.GetSection("Identity").AsEnumerable(makePathsRelative: true))
    if (setting.Value is { } value && !(browserHarness && setting.Key.StartsWith("Clients:BrowserHarness:", StringComparison.OrdinalIgnoreCase)))
        identity.WithEnvironment($"Identity__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}", value);

var ai = AddApi<Projects.BankSphere_AI_Api>("banksphere-ai-api")
    .WithReference(identity)
    .WithReference(qdrant).WaitFor(qdrant)
    .WithReference(agentState).WaitFor(agentState)
    .WithReference(redis, connectionName: "ai-execution-cache")
    .WithHttpHealthCheck("/health/ready");
foreach (var setting in builder.Configuration.GetSection("BankingAi").AsEnumerable(makePathsRelative: true))
{
    if (setting.Value is { } value)
        ai.WithEnvironment($"BankingAi__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}", value);
}

foreach (var setting in builder.Configuration.GetSection("BankingState").AsEnumerable(makePathsRelative: true))
{
    if (setting.Value is { } value && !setting.Key.Equals("KeyCertificatePassword", StringComparison.OrdinalIgnoreCase))
        ai.WithEnvironment($"BankingState__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}", value);
}
if (!string.IsNullOrEmpty(builder.Configuration["Parameters:ai-state-key-password"]))
    ai.WithEnvironment("BankingState__KeyCertificatePassword", builder.AddParameter("ai-state-key-password", secret: true));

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

if (demoActivityDate is not null)
{
    customers.WithEnvironment("Database__DemoActivityDate", demoActivityDate);
    transactions.WithEnvironment("Database__DemoActivityDate", demoActivityDate);
}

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

ai.WithReference(customers).WithReference(transactions).WithReference(fraud);

var compliance = AddApi<Projects.BankSphere_Compliance_Api>("banksphere-compliance-api")
    .WithBankingDatabase(sql.AddDatabase("compliance-db", "BankSphere_Compliance"), seed: developmentAccess || demoActivityDate is not null)
    .WithHttpHealthCheck("/health/ready");

var credit = AddApi<Projects.BankSphere_CreditAssessment_Api>("banksphere-creditassessment-api")
    .WithBankingDatabase(sql.AddDatabase("credit-db", "BankSphere_CreditAssessment"), seed: developmentAccess || demoActivityDate is not null)
    .WithReference(customers)
    .WithEnvironment("Services__Customers", "http://banksphere-customers-api")
    .WithHttpHealthCheck("/health/ready");

foreach (var service in new[] { customers, accounts, transactions, fraud, compliance, credit })
{
    service.WithReference(identity)
        .WaitFor(identity);
}

// Development uses generated token certificates; production keeps its required external configuration.
identity.WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName);

var mcp = AddApi<Projects.BankSphere_McpServer>("banksphere-mcpserver")
    .WithReference(identity).WaitFor(identity)
    .WithReference(transactions).WithReference(customers).WithReference(fraud).WithReference(credit).WithReference(ai)
    .WithHttpHealthCheck("/health/ready");

foreach (var setting in builder.Configuration.GetSection("BankingMcp:Grants").AsEnumerable(makePathsRelative: true))
{
    if (setting.Value is not { } value)
        continue;
    var key = $"BankingMcp__Grants__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}";
    mcp.WithEnvironment(key, value);
    fraud.WithEnvironment(key, value);
    credit.WithEnvironment(key, value);
}

if (builder.Environment.IsDevelopment())
{
    var proofKey = builder.AddParameter("mcp-proof-key",
        value: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
        secret: true, publishValueAsDefault: false);
    mcp.WithEnvironment("BankingMcp__ProofKey", proofKey);
    ai.WithEnvironment("BankingMcp__ProofKey", proofKey)
        .WithEnvironment("BankingMcp__Endpoint", $"{mcp.GetEndpoint("http")}/mcp");
    mcp.WithEnvironment("Services__Transactions", "http://banksphere-transactions-api")
        .WithEnvironment("Services__Customers", "http://banksphere-customers-api")
        .WithEnvironment("Services__Cases", "http://banksphere-fraudinvestigation-api")
        .WithEnvironment("Services__Credit", "http://banksphere-creditassessment-api")
        .WithEnvironment("Services__Knowledge", "http://banksphere-ai-api");
}

var a2a = AddApi<Projects.BankSphere_A2AHost>("banksphere-a2ahost",
        httpsPort: builder.Environment.IsDevelopment() ? null : 7187, httpPort: 5087)
    .WithHttpHealthCheck("/health/ready")
    .WithReference(identity).WithReference(ai);
if (builder.Configuration["BankingA2A:IdentityAuthority"] is { Length: > 0 } authority)
    a2a.WithEnvironment("Authentication__Authority", authority);
var a2aProof = builder.Environment.IsDevelopment()
    && string.IsNullOrWhiteSpace(builder.Configuration["Parameters:a2a-proof-key"])
    ? builder.AddParameter("a2a-proof-key", value: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
        secret: true, publishValueAsDefault: false)
    : builder.AddParameter("a2a-proof-key", secret: true);
a2a.WithEnvironment("BankingA2A__ProofKey", a2aProof);
ai.WithEnvironment("BankingA2A__ProofKey", a2aProof);
if (builder.Environment.IsDevelopment())
{
    a2a.WithEnvironment("BankingA2A__PublicEndpoint", $"{a2a.GetEndpoint("http")}/a2a")
        .WithEnvironment("BankingA2A__KnowledgeOrigin", $"{ai.GetEndpoint("http")}/");
    ai.WithEnvironment("BankingA2A__Endpoint", $"{a2a.GetEndpoint("http")}/a2a");
}
foreach (var setting in builder.Configuration.GetSection("BankingA2A").AsEnumerable(makePathsRelative: true))
{
    if (setting.Value is not { } value || setting.Key is "ProofKey" or "IdentityAuthority")
        continue;
    var name = "BankingA2A__" + setting.Key.Replace(":", "__", StringComparison.Ordinal);
    if (!setting.Key.Equals("Endpoint", StringComparison.OrdinalIgnoreCase))
        a2a.WithEnvironment(name, value);
    if (setting.Key is "Timeout" || !builder.Environment.IsDevelopment() && setting.Key is "Endpoint")
        ai.WithEnvironment(name, value);
}

var gateway = AddApi<Projects.BankSphere_Gateway>("banksphere-gateway", https: true, httpsPort: browserPort)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health/ready", endpointName: "https");
foreach (var api in new[] { identity, customers, accounts, transactions, fraud, compliance, credit, ai })
    gateway.WithReference(api).WaitFor(api);

foreach (var resource in new[] { gateway, customers, accounts, transactions, fraud, compliance, credit, ai, a2a, mcp })
{
    if (resource.Resource.Name != "banksphere-a2ahost" || string.IsNullOrWhiteSpace(builder.Configuration["BankingA2A:IdentityAuthority"]))
    {
        if (string.IsNullOrWhiteSpace(publicIssuer))
            resource.WithEnvironment("Authentication__Authority", identityEndpoint);
        else
            resource.WithEnvironment("Authentication__Authority", publicIssuer);
        resource.WithEnvironment("Authentication__SessionCheckOrigin", identityEndpoint);
    }
}

foreach (var setting in builder.Configuration.GetSection("BankingResources").AsEnumerable(makePathsRelative: true))
{
    if (setting.Value is not { } value)
        continue;
    var name = $"BankingResources__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}";
    foreach (var resource in new[] { customers, accounts, transactions, fraud, compliance, credit, ai })
        resource.WithEnvironment(name, value);
}

if (developmentAccess)
{
    var file = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", ".local", "development-access.json"));
    var grants = new ConfigurationBuilder().AddJsonFile(file, optional: true, reloadOnChange: false).Build();
    foreach (var subject in grants.GetSection("Subjects").GetChildren())
    {
        if (!Guid.TryParseExact(subject.Key, "D", out var id) || id == Guid.Empty || subject.Key != id.ToString("D"))
            throw new InvalidOperationException("A development grant subject must be a canonical Identity GUID.");
        if (builder.Configuration.GetSection($"BankingResources:Subjects:{subject.Key}").Exists() ||
            builder.Configuration.GetSection($"BankingState:CasesByInvestigator:{subject.Key}").Exists())
            throw new InvalidOperationException("A development grant subject cannot also use independently configured grants.");

        foreach (var direction in new[] { "Read", "Write" })
        foreach (var resourceGroup in subject.GetSection(direction).GetChildren())
        {
            if (resourceGroup.Key is not ("Customers" or "Accounts" or "Transactions" or "FraudCases"
                or "CreditApplications" or "ComplianceCases" or "FraudHistories"))
                throw new InvalidOperationException("Unknown development grant resource.");
            foreach (var grant in ExactIds(resourceGroup))
                foreach (var resource in new[] { customers, accounts, transactions, fraud, compliance, credit, ai })
                    resource.WithEnvironment($"BankingResources__Subjects__{subject.Key}__{direction}__{resourceGroup.Key}__{grant.Key}", grant.Value);
        }

        var caseReads = ExactIds(subject.GetSection("Read:FraudCases")).Select(grant => grant.Value).ToHashSet(StringComparer.Ordinal);
        var caseWrites = ExactIds(subject.GetSection("Write:FraudCases")).Select(grant => grant.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var approval in ExactIds(subject.GetSection("Approvals")))
        {
            if (subject["Persona"] != "FraudReviewer" || !caseReads.Contains(approval.Value) || caseWrites.Contains(approval.Value))
                throw new InvalidOperationException("Development AI approval requires a FraudReviewer with case read access and a separate case writer.");
            ai.WithEnvironment($"BankingState__CasesByInvestigator__{subject.Key}__{approval.Key}", approval.Value);
        }
    }
}

foreach (var setting in builder.Configuration.GetSection("Gateway").AsEnumerable(makePathsRelative: true))
    if (setting.Value is { } value)
        gateway.WithEnvironment($"Gateway__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}", value);

await builder.Build().RunAsync();

static IEnumerable<KeyValuePair<string, string>> ExactIds(IConfigurationSection section)
{
    foreach (var item in section.GetChildren())
    {
        if (!uint.TryParse(item.Key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)
            || !Guid.TryParseExact(item.Value, "D", out var id) || id == Guid.Empty || item.GetChildren().Any())
            throw new InvalidOperationException("Development resource grants must contain exact non-empty GUIDs.");
        yield return new(item.Key, id.ToString("D"));
    }
}

IResourceBuilder<ProjectResource> AddApi<TProject>(string name, int? httpsPort = null, int? httpPort = null, bool https = false)
    where TProject : IProjectMetadata, new()
{
    var project = builder.AddProject<TProject>(name, launchProfileName: null);
    if (https || httpsPort.HasValue)
    {
        project.WithHttpsEndpoint(port: httpsPort);
    }
    else
    {
        project.WithHttpEndpoint(port: httpPort);
    }

    if (builder.Environment.IsDevelopment())
    {
        var endpoint = project.GetEndpoint(https || httpsPort.HasValue ? "https" : "http");
        project.WithEnvironment("ASPNETCORE_ENVIRONMENT", Environments.Development)
            .WithEnvironment("DOTNET_ENVIRONMENT", Environments.Development);
        if (name != "banksphere-gateway")
            project.WithUrl($"{endpoint}/swagger", "Swagger");
    }

    if (name != "banksphere-identity-api")
    {
        if (builder.Configuration["Authentication:Mode"] is { } mode)
            project.WithEnvironment("Authentication__Mode", mode);
        foreach (var setting in builder.Configuration.GetSection("Authentication:Entra").AsEnumerable(makePathsRelative: true))
        {
            if (setting.Value is { } value)
                project.WithEnvironment($"Authentication__Entra__{setting.Key.Replace(":", "__", StringComparison.Ordinal)}", value);
        }
        foreach (var option in new[] { "KeyVaultUri", "ManagedIdentityClientId" })
        {
            if (builder.Configuration[$"Security:{option}"] is { } value)
                project.WithEnvironment($"Security__{option}", value);
        }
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
