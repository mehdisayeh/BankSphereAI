using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BankSphere.ServiceDefaults;
using BankSphere.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Fact]
    public async Task EnterpriseJwtEnforcesClientTenantAudienceRoleAndResourceBoundaries()
    {
        using var signing = RSA.Create(2048);
        using var foreign = RSA.Create(2048);
        var tenant = Guid.NewGuid();
        var audience = Guid.NewGuid();
        var userClient = Guid.NewGuid();
        var serviceClient = Guid.NewGuid();
        var actor = Guid.NewGuid();
        var customer = Guid.NewGuid();
        var account = Guid.NewGuid();
        var transaction = Guid.NewGuid();
        var application = Guid.NewGuid();
        var complianceCase = Guid.NewGuid();
        var writeOnlyOfficer = Guid.NewGuid();
        var issuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        var key = new RsaSecurityKey(signing) { KeyId = "signed-development-fixture" };
        await using var app = Build();
        await app.StartAsync();
        using var client = app.GetTestClient();
        var allowed = $"/customers/{customer:D}";
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, null));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(allowed, Token()));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync($"{allowed}/eligibility", Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/customers/{Guid.NewGuid():D}", Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/investigations/{customer:D}", Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(allowed, Token(subject: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, Token(directory: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, Token(appId: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, Token(aud: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, Token(expired: true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(allowed, Token(signer: new RsaSecurityKey(foreign) { KeyId = key.KeyId })));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(allowed, Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync("/customers", null));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync("/customers", Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync("/customers", Token(directory: Guid.NewGuid())));
        Assert.Equal(customer, Assert.Single(await CollectionAsync(Token())));
        Assert.Empty(await CollectionAsync(Token(subject: Guid.NewGuid())));
        Assert.Equal(account, Assert.Single(await CollectionAsync(Token(), "/accounts")));
        var scopedAccounts = $"/customers/{customer:D}/accounts";
        Assert.Equal(account, Assert.Single(await CollectionAsync(Token(), scopedAccounts)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedAccounts, Token(subject: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/customers/{Guid.NewGuid():D}/accounts", Token()));

        var accountPath = $"/accounts/{account:D}";
        var balancePath = accountPath + "/balance";
        var accountWriter = Token(subject: writeOnlyOfficer, complianceOfficer: true);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(balancePath, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(balancePath, accountWriter));
        Assert.Equal(HttpStatusCode.Forbidden, await WriteStatusAsync(accountPath, Token(complianceOfficer: true), "/freeze"));
        Assert.Equal(HttpStatusCode.OK, await WriteStatusAsync(accountPath, accountWriter, "/freeze"));
        Assert.Equal(HttpStatusCode.NotFound, await WriteStatusAsync($"/accounts/{Guid.NewGuid():D}", accountWriter, "/freeze"));
        Assert.Equal(HttpStatusCode.Forbidden, await WriteStatusAsync(accountPath, Token(appOnly: true), "/freeze"));

        var scopedTransactions = $"/customers/{customer:D}/transactions";
        var accountTransactions = $"/accounts/{account:D}/transactions";
        Assert.Equal(transaction, Assert.Single(await CollectionAsync(Token(), "/transactions")));
        Assert.Equal(transaction, Assert.Single(await CollectionAsync(Token(), scopedTransactions)));
        Assert.Equal(transaction, Assert.Single(await CollectionAsync(Token(), accountTransactions)));
        Assert.Empty(await CollectionAsync(Token(subject: Guid.NewGuid()), "/transactions"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync("/transactions", Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedTransactions, Token(subject: Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/accounts/{Guid.NewGuid():D}/transactions", Token()));

        const string fraudDirectory = "/investigations";
        var scopedFraud = $"/transactions/{transaction:D}/investigations";
        var reviewer = Token(fraudReviewer: true);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(fraudDirectory, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(fraudDirectory, Token(directory: Guid.NewGuid(), fraudReviewer: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(fraudDirectory, Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(fraudDirectory, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedFraud, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/transactions/{Guid.NewGuid():D}/investigations", reviewer));
        Assert.Equal(customer, Assert.Single(await CollectionAsync(reviewer, fraudDirectory)));
        Assert.Equal(customer, Assert.Single(await CollectionAsync(reviewer, scopedFraud)));
        Assert.Empty(await CollectionAsync(Token(subject: Guid.NewGuid(), fraudReviewer: true), fraudDirectory));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedFraud, Token(subject: Guid.NewGuid(), fraudReviewer: true)));

        const string creditDirectory = "/credit-applications";
        var scopedCredit = $"/customers/{customer:D}/credit-applications";
        var officer = Token(creditAnalyst: true);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(creditDirectory, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(creditDirectory, Token(directory: Guid.NewGuid(), creditAnalyst: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(creditDirectory, Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(creditDirectory, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedCredit, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/customers/{Guid.NewGuid():D}/credit-applications", officer));
        Assert.Equal(application, Assert.Single(await CollectionAsync(officer, creditDirectory)));
        Assert.Equal(application, Assert.Single(await CollectionAsync(officer, scopedCredit)));
        Assert.Empty(await CollectionAsync(Token(subject: Guid.NewGuid(), creditAnalyst: true), creditDirectory));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedCredit, Token(subject: Guid.NewGuid(), creditAnalyst: true)));

        const string complianceDirectory = "/compliance-cases";
        var scopedCompliance = $"/customers/{customer:D}/compliance-cases";
        var complianceOfficer = Token(complianceOfficer: true);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(complianceDirectory, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(complianceDirectory, Token(directory: Guid.NewGuid(), complianceOfficer: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(complianceDirectory, Token(appOnly: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(complianceDirectory, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedCompliance, Token()));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync($"/customers/{Guid.NewGuid():D}/compliance-cases", complianceOfficer));
        Assert.Equal(complianceCase, Assert.Single(await CollectionAsync(complianceOfficer, complianceDirectory)));
        Assert.Equal(complianceCase, Assert.Single(await CollectionAsync(complianceOfficer, scopedCompliance)));
        Assert.Empty(await CollectionAsync(Token(subject: Guid.NewGuid(), complianceOfficer: true), complianceDirectory));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(scopedCompliance, Token(subject: Guid.NewGuid(), complianceOfficer: true)));

        var casePath = $"/compliance-cases/{complianceCase:D}";
        var writerToken = Token(subject: writeOnlyOfficer, complianceOfficer: true);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(casePath, writerToken));
        Assert.Equal(HttpStatusCode.Forbidden, await WriteStatusAsync(casePath, complianceOfficer));
        Assert.Equal(HttpStatusCode.OK, await WriteStatusAsync(casePath, writerToken));
        Assert.Equal(HttpStatusCode.NotFound, await WriteStatusAsync($"/compliance-cases/{Guid.NewGuid():D}", writerToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await WriteStatusAsync(casePath,
            Token(subject: writeOnlyOfficer, directory: Guid.NewGuid(), complianceOfficer: true)));
        Assert.Equal(HttpStatusCode.Forbidden, await WriteStatusAsync(casePath, Token(appOnly: true)));

        async Task<HttpStatusCode> WriteStatusAsync(string path, string token, string action = "/review-start")
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path + action);
            request.Headers.Authorization = new("Bearer", token);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        WebApplication Build()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
            builder.WebHost.UseTestServer();
            builder.Configuration["Authentication:Mode"] = "Entra";
            builder.Configuration["Authentication:Entra:TenantId"] = tenant.ToString("D");
            builder.Configuration["Authentication:Entra:Audience"] = audience.ToString("D");
            builder.Configuration["Authentication:Entra:UserClients:0"] = userClient.ToString("D");
            builder.Configuration["Authentication:Entra:ServiceClients:0"] = serviceClient.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:Customers:0"] = customer.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:Accounts:0"] = account.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:Transactions:0"] = transaction.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:FraudCases:0"] = customer.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:CreditApplications:0"] = application.ToString("D");
            builder.Configuration[$"Authentication:Entra:Resources:{actor:D}:ComplianceCases:0"] = complianceCase.ToString("D");
            builder.Configuration[$"Authentication:Entra:WriteResources:{writeOnlyOfficer:D}:ComplianceCases:0"] = complianceCase.ToString("D");
            builder.Configuration[$"Authentication:Entra:WriteResources:{writeOnlyOfficer:D}:Accounts:0"] = account.ToString("D");
            builder.AddBankingApi();
            builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var metadata = new OpenIdConnectConfiguration { Issuer = issuer };
                metadata.SigningKeys.Add(key);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
            });
            var host = builder.Build();
            host.UseBankingApi();
            var resources = host.MapGroup("").RequireBankingResources();
            resources.MapGet("/compliance-cases/{id:guid}", () => Results.Ok())
                .RequireAuthorization("compliance-officer").RequireBankingResource(BankingResource.ComplianceCases);
            resources.MapPost("/compliance-cases/{id:guid}/review-start", () => Results.Ok())
                .RequireAuthorization("compliance-officer").RequireOperationalWrite(BankingResource.ComplianceCases);
            resources.MapGet("/customers", (HttpContext http) =>
                    http.BankingCollectionReadIds(BankingResource.Customers))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Customers);
            resources.MapGet("/accounts/{id:guid}/balance", () => Results.Ok())
                .RequireAuthorization("banking-reader").RequireBankingResource(BankingResource.Accounts);
            resources.MapPost("/accounts/{id:guid}/freeze", () => Results.Ok())
                .RequireAuthorization("compliance-officer").RequireOperationalWrite(BankingResource.Accounts);
            resources.MapGet("/accounts", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.Accounts))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Accounts);
            resources.MapGet("/customers/{customerId:guid}/accounts", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.Accounts))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Accounts)
                .RequireBankingResource(BankingResource.Customers, "customerId");
            resources.MapGet("/transactions", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.Transactions))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Transactions);
            resources.MapGet("/customers/{customerId:guid}/transactions", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.Transactions))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Transactions)
                .RequireBankingResource(BankingResource.Customers, "customerId");
            resources.MapGet("/accounts/{accountId:guid}/transactions", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.Transactions))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.Transactions)
                .RequireBankingResource(BankingResource.Accounts, "accountId");
            resources.MapGet("/customers/{id:guid}", (Guid id) => id).RequireAuthorization("banking-reader")
                .RequireBankingResource(BankingResource.Customers);
            resources.MapGet("/customers/{id:guid}/eligibility", (Guid id) => id).RequireAuthorization("banking-reader");
            resources.MapGet("/investigations", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.FraudCases))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.FraudCases);
            resources.MapGet("/transactions/{transactionId:guid}/investigations",
                    (HttpContext http) => http.BankingCollectionReadIds(BankingResource.FraudCases))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.FraudCases)
                .RequireBankingResource(BankingResource.Transactions, "transactionId");
            resources.MapGet("/investigations/{id:guid}", (Guid id) => id).RequireAuthorization("banking-reader", "fraud-reviewer")
                .RequireBankingResource(BankingResource.FraudCases);
            resources.MapGet("/credit-applications", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.CreditApplications))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.CreditApplications);
            resources.MapGet("/customers/{customerId:guid}/credit-applications",
                    (HttpContext http) => http.BankingCollectionReadIds(BankingResource.CreditApplications))
                .RequireAuthorization("banking-reader").RequiresScopedBankingCollection(BankingResource.CreditApplications)
                .RequireBankingResource(BankingResource.Customers, "customerId");
            resources.MapGet("/compliance-cases", (HttpContext http) => http.BankingCollectionReadIds(BankingResource.ComplianceCases))
                .RequireAuthorization("compliance-officer").RequiresScopedBankingCollection(BankingResource.ComplianceCases);
            resources.MapGet("/customers/{customerId:guid}/compliance-cases",
                    (HttpContext http) => http.BankingCollectionReadIds(BankingResource.ComplianceCases))
                .RequireAuthorization("compliance-officer").RequiresScopedBankingCollection(BankingResource.ComplianceCases)
                .RequireBankingResource(BankingResource.Customers, "customerId");
            return host;
        }

        async Task<HttpStatusCode> StatusAsync(string path, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        async Task<Guid[]> CollectionAsync(string token, string path = "/customers")
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<Guid[]>())!;
        }

        string Token(Guid? aud = null, Guid? directory = null, Guid? appId = null, Guid? subject = null,
            bool expired = false, bool appOnly = false, SecurityKey? signer = null, bool fraudReviewer = false, bool creditAnalyst = false, bool complianceOfficer = false)
        {
            var claims = new Dictionary<string, object>
            {
                ["ver"] = "2.0", ["tid"] = (directory ?? tenant).ToString("D"), ["oid"] = (subject ?? actor).ToString("D"),
                ["azp"] = (appId ?? (appOnly ? serviceClient : userClient)).ToString("D"),
                ["roles"] = appOnly ? "AIServiceIdentity" : fraudReviewer ? "FraudInvestigator" : creditAnalyst ? "CreditAnalyst" : complianceOfficer ? "ComplianceOfficer" : "BankingCustomer",
                ["role"] = "fraud-reviewer", ["permission"] = "fraud-reviewer", ["sub"] = Guid.NewGuid().ToString("D")
            };
            if (appOnly)
                claims["idtyp"] = "app";
            else
                claims["scp"] = "Banking.Access";
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer, Audience = (aud ?? audience).ToString("D"), Claims = claims, TokenType = "JWT",
                SigningCredentials = new SigningCredentials(signer ?? key, SecurityAlgorithms.RsaSha256),
                NotBefore = DateTime.UtcNow.AddMinutes(-10), Expires = DateTime.UtcNow.AddMinutes(expired ? -5 : 5)
            });
        }
    }

    [Fact]
    public async Task SqlAuditSerializesConcurrentAppendsAndDetectsTampering()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration["ConnectionStrings:security-audit"] = fixture.Connection;
        builder.Configuration["Security:AuditKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        builder.AddBankingApi();
        await using var app = builder.Build();
        var audit = app.Services.GetRequiredService<IAppendOnlySecurityAudit>();
        var records = Enumerable.Range(0, 4).Select(_ => audit.AppendAsync(new SecurityAuditRecord("fixture-user", "approval.test",
            Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, "allowed", Guid.NewGuid().ToString("D")), default));
        await Task.WhenAll(records);
        var initial = await audit.VerifyAsync(default);
        Assert.True(initial.Valid);
        Assert.Equal(4, initial.Count);

        await using var sql = new SqlConnection(fixture.Connection);
        await sql.OpenAsync();
        await using var alter = new SqlCommand("UPDATE dbo.security_audit SET payload=0x00 WHERE position=2", sql);
        Assert.Equal(1, await alter.ExecuteNonQueryAsync());
        Assert.False((await audit.VerifyAsync(default)).Valid);
    }
}
