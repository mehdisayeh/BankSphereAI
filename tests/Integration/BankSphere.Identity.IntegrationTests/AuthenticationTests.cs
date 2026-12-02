using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankSphere.Customers.Application;
using BankSphere.Customers.Domain;
using BankSphere.Customers.Infrastructure;
using BankSphere.Identity.Infrastructure;
using BankSphere.Identity.Application;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using BankSphere.Persistence.Tests;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests(IdentityFixture fixture) : IClassFixture<IdentityFixture>
{
    private static readonly string[] EscalatedRoles = ["banking-operator"];
    private static readonly string[] CustomerSummaryProperties = ["customerNumber", "displayName", "id", "kycStatus", "segment", "status", "type"];

    [Fact]
    public async Task DiscoveryAdvertisesPublicEndpointsWhenServedOnPrivateIdentityOrigin()
    {
        using var client = fixture.Client();
        client.BaseAddress = new Uri("https://private-identity.test/");
        var metadata = await client.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");
        Assert.Equal("https://identity.test/", metadata.GetProperty("issuer").GetString());
        Assert.Equal("https://identity.test/connect/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://identity.test/connect/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://identity.test/.well-known/jwks", metadata.GetProperty("jwks_uri").GetString());
        Assert.Equal("S256", Assert.Single(metadata.GetProperty("code_challenge_methods_supported").EnumerateArray()).GetString());
        var keys = await client.GetFromJsonAsync<JsonElement>("/.well-known/jwks");
        Assert.NotEmpty(keys.GetProperty("keys").EnumerateArray());
    }

    [Fact]
    public async Task PkceVerifierIsRequiredAndCodeReplayRevokesTheSession()
    {
        var (user, password) = await fixture.UserAsync("banking-reader");
        using var browser = fixture.Browser(); await IdentityFixture.AddCsrfAsync(browser);
        using var login = await browser.PostAsJsonAsync("/identity/login", new { user.Email, password }); Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var (firstCode, _) = await IdentityFixture.AuthorizeAsync(browser);
        using var wrong = await browser.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = "integration-client", ["redirect_uri"] = "https://client.test/callback",
            ["code"] = firstCode, ["code_verifier"] = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32))
        }));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        var (code, verifier) = await IdentityFixture.AuthorizeAsync(browser);
        var parameters = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = "integration-client", ["redirect_uri"] = "https://client.test/callback",
            ["code"] = code, ["code_verifier"] = verifier
        };
        using var first = await browser.PostAsync("/connect/token", new FormUrlEncodedContent(parameters)); first.EnsureSuccessStatusCode();
        var token = await first.Content.ReadFromJsonAsync<JsonElement>();
        using var replay = await browser.PostAsync("/connect/token", new FormUrlEncodedContent(parameters)); Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var client = fixture.Client(token.GetProperty("access_token").GetString());
        using var denied = await client.GetAsync("/identity/me"); Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task RefreshScopeCanBeReducedButNotExpanded()
    {
        var token = await fixture.TokensAsync("banking-reader");
        using var client = fixture.Client();
        using var reduced = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = "integration-client",
            ["refresh_token"] = token.GetProperty("refresh_token").GetString()!, ["scope"] = "openid offline_access"
        }));
        var json = await reduced.Content.ReadFromJsonAsync<JsonElement>(); Assert.True(reduced.IsSuccessStatusCode, json.ToString());
        await using var bank = await fixture.BankingAppAsync("Customers"); using var api = bank.GetTestClient(); api.BaseAddress = new Uri("https://banking.test/");
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.GetProperty("access_token").GetString());
        using var denied = await api.GetAsync(fixture.CustomerRoute); Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var expanded = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = "integration-client",
            ["refresh_token"] = json.GetProperty("refresh_token").GetString()!, ["scope"] = "openid banking offline_access"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, expanded.StatusCode);
    }

    [Fact]
    public async Task PasswordGrantAndPlainHttpAreRejected()
    {
        using var client = fixture.Client();
        using var unsupported = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["grant_type"] = "password", ["client_id"] = "integration-client", ["username"] = "synthetic@example.invalid", ["password"] = IdentityFixture.Password() }));
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        using var insecure = await client.GetAsync("http://identity.test/identity/antiforgery"); Assert.Equal(HttpStatusCode.BadRequest, insecure.StatusCode);
    }

    [Fact]
    public async Task ConcurrentRefreshAllowsOnlyOneRedemption()
    {
        var token = await fixture.TokensAsync("banking-reader");
        var refresh = token.GetProperty("refresh_token").GetString()!;
        var responses = await Task.WhenAll(fixture.RefreshAsync(refresh), fixture.RefreshAsync(refresh));
        try
        {
            Assert.Single(responses, response => response.IsSuccessStatusCode);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Fact]
    public async Task DeploymentProvisioningUsesOnlyExistingRolesAndHasNoHttpRoute()
    {
        var (user, _) = await fixture.UserAsync();
        using var scope = fixture.App.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<GrantRoleCommandHandler>();
        await Assert.ThrowsAsync<BusinessException>(() => handler.Handle(new(user.Email!, "administrator"), default));
        await handler.Handle(new(user.Email!, "banking-reader"), default);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.IsInRoleAsync((await users.FindByIdAsync(user.Id.ToString()))!, "banking-reader"));
        using var client = fixture.Client();
        using var route = await client.PostAsJsonAsync("/identity/grant-role", new { email = user.Email, role = "banking-operator" });
        Assert.Equal(HttpStatusCode.NotFound, route.StatusCode);
    }

    [Fact]
    public async Task PermissionRemovalIsEffectiveImmediatelyAndIdentityOutagesFailClosed()
    {
        var token = await fixture.TokensAsync("banking-reader");
        var access = token.GetProperty("access_token").GetString()!;
        await using (var unavailable = await fixture.BankingAppAsync("Customers", sessionUnavailable: true))
        {
            using var client = unavailable.GetTestClient(); client.BaseAddress = new Uri("https://banking.test/");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await client.GetAsync(fixture.CustomerRoute); Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var scope = fixture.App.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var grant = await db.RolePermissions.SingleAsync(value => value.PermissionName == "banking-reader");
        db.RolePermissions.Remove(grant); await db.SaveChangesAsync();
        try
        {
            await using var bank = await fixture.BankingAppAsync("Customers"); using var client = bank.GetTestClient();
            client.BaseAddress = new Uri("https://banking.test/"); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var response = await client.GetAsync(fixture.CustomerRoute); Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally { db.RolePermissions.Add(grant); await db.SaveChangesAsync(); }
    }

    [Fact]
    public void ProductionCannotStartWithDevelopmentSigningKeys()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Banking"] = fixture.Connection,
            ["Identity:DataProtection:Directory"] = Path.GetTempPath()
        });
        var error = Assert.Throws<InvalidOperationException>(() => BankSphere.Identity.Api.Extensions.DependencyInjection.AddIdentityServices(builder));
        Assert.Contains("SigningCertificate", error.Message, StringComparison.Ordinal);
    }
    [Fact]
    public async Task IdentitySchemaAndHistoryMatchTheModel()
    {
        using var scope = fixture.App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var result = await SqlSchemaVerifier.VerifyAsync(database, "identity");
        Assert.NotEmpty(result.Tables);
        Assert.Equal(database.Database.GetMigrations(), result.AppliedMigrations);
        Assert.Contains(result.AppliedMigrations, migration => migration.EndsWith("_AddAdministrationAudit", StringComparison.Ordinal));
        Assert.Contains(result.AppliedMigrations, migration => migration.EndsWith("_AddManagedResourceGrants", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublicRegistrationCannotAssignRolesAndRequiresEmailConfirmation()
    {
        var email = Guid.NewGuid().ToString("N") + "@example.invalid"; var password = IdentityFixture.Password();
        using var browser = fixture.Browser(); await IdentityFixture.AddCsrfAsync(browser);
        using var registration = await browser.PostAsJsonAsync("/identity/register", new
            { email, password, displayName = "Synthetic", roles = EscalatedRoles, customerId = Guid.NewGuid(), emailConfirmed = true });
        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);
        using var denied = await browser.PostAsJsonAsync("/identity/login", new { email, password });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(email))!;
        Assert.False(user.EmailConfirmed); Assert.Null(user.CustomerId); Assert.Empty(await users.GetRolesAsync(user));
        Assert.NotEqual(password, user.PasswordHash);
        Assert.NotEqual(PasswordVerificationResult.Failed, users.PasswordHasher.VerifyHashedPassword(user, user.PasswordHash!, password));
        using var confirmation = await browser.PostAsJsonAsync("/identity/confirm-email", new { email, token = fixture.Notifications.Token(email, "confirm-email") });
        Assert.Equal(HttpStatusCode.NoContent, confirmation.StatusCode);
        using var login = await browser.PostAsJsonAsync("/identity/login", new { email, password });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
    }

    [Fact]
    public async Task LoginRequiresCsrfAndWrongPasswordsLockTheAccount()
    {
        var (user, password) = await fixture.UserAsync(); using var browser = fixture.Browser();
        using var noCsrf = await browser.PostAsJsonAsync("/identity/login", new { user.Email, password });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        await IdentityFixture.AddCsrfAsync(browser);
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await browser.PostAsJsonAsync("/identity/login", new { user.Email, password = IdentityFixture.Password() });
            Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        }
        using var locked = await browser.PostAsJsonAsync("/identity/login", new { user.Email, password });
        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByIdAsync(user.Id.ToString()))!));
    }

    [Theory]
    [InlineData("Customers")]
    [InlineData("Accounts")]
    [InlineData("Transactions")]
    [InlineData("FraudInvestigation")]
    [InlineData("Compliance")]
    [InlineData("CreditAssessment")]
    public async Task EveryBankingApiValidatesIdentityJwtAndEnforcesItsPolicy(string context)
    {
        var role = context == "Compliance" ? "compliance-officer" : "banking-reader";
        var token = (await fixture.TokensAsync(role)).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var route = context switch
        {
            "Customers" => fixture.CustomerRoute, "Accounts" => fixture.AccountRoute, "Transactions" => fixture.TransactionsRoute,
            "FraudInvestigation" => fixture.FraudRoute, "Compliance" => fixture.ComplianceRoute, _ => fixture.CreditRoute
        };
        var resource = context switch
        {
            "Transactions" => "Accounts", "FraudInvestigation" => "FraudCases",
            "Compliance" => "ComplianceCases", "CreditAssessment" => "CreditApplications", _ => context
        };
        var id = route.Split('/')[2];
        await using var app = await fixture.BankingAppAsync(context, resourceSettings: new()
        {
            [$"BankingResources:Subjects:{subject}:Read:{resource}:0"] = id
        });
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://banking.test/");
        using var anonymous = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var authorized = await client.GetAsync(route);
        Assert.True(authorized.StatusCode == HttpStatusCode.OK, $"{context}: {authorized.StatusCode} {await authorized.Content.ReadAsStringAsync()}");
        using var otherResource = await client.GetAsync(route.Replace(id, Guid.NewGuid().ToString(), StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, otherResource.StatusCode);
        var otherSubject = (await fixture.TokensAsync(role)).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherSubject);
        using var otherActor = await client.GetAsync(route);
        Assert.Equal(HttpStatusCode.NotFound, otherActor.StatusCode);
        var unprivileged = (await fixture.TokensAsync()).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", unprivileged);
        using var forbidden = await client.GetAsync(route); Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token[..^8] + "tampered");
        using var tampered = await client.GetAsync(route); Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);
    }

    [Fact]
    public async Task CustomerDirectorySearchFiltersAndPagesOnlyReadGrantedCustomers()
    {
        var now = DateTimeOffset.UtcNow;
        var financial = new FinancialProfile("Tester", EmploymentStatus.Employed, null, null, "Test", "Salary", "Savings", "Salary");
        var tag = Guid.NewGuid().ToString("N");
        Customer Individual(string lastName, string email, string? phone = null)
        {
            var customer = Customer.RegisterCustomer(CustomerType.Individual, CustomerSegment.Retail,
                new("Avery", lastName, null, new(1990, 1, 1), "Paris", "FR", "FR"),
                null, financial, "Test", "en", "email", now);
            customer.UpdateContactInformation("email", email, now);
            if (phone is not null) customer.UpdateContactInformation("phone", phone, now);
            return customer;
        }

        var first = Individual("Directory", $"personal-{tag}@example.invalid", "+33 123456789");
        var second = Individual("Directory", $"second-{tag}@example.invalid");
        var hidden = Individual("Directory", $"private-{tag}@example.invalid", "+33 987654321");
        var company = Customer.RegisterCustomer(CustomerType.LegalEntity, CustomerSegment.Corporate, null,
            new("Zenith Directory", "123", new(2000, 1, 1), "Technology", "SAS", "FR"),
            financial, "Test", "en", "email", now);
        company.AddIdentityDocument("registration", "FR", new(2020, 1, 1), DateOnly.FromDateTime(now.UtcDateTime).AddYears(1), "synthetic", now);
        company.VerifyIdentity(company.IdentityDocuments.Single().Id, now.AddDays(30), now);
        company.ChangeCustomerStatus(CustomerStatus.Active, now);

        await using (var context = new CustomersDbContext(fixture.Options<CustomersDbContext>("customers")))
        {
            context.Customers.AddRange(first, second, company, hidden);
            await context.SaveChangesAsync();
        }

        var token = (await fixture.TokensAsync("banking-reader", "banking-operator")).GetProperty("access_token").GetString()!;
        var otherToken = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var otherSubject = new JsonWebToken(otherToken).Subject;
        await using var app = await fixture.BankingAppAsync("Customers", resourceSettings: new()
        {
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:1"] = second.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:2"] = company.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:Customers:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{otherSubject}:Read:Customers:0"] = hidden.Id.ToString()
        });
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://banking.test/");
        using var anonymous = await client.GetAsync("/customers");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var operatorOnly = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", operatorOnly);
        using var forbidden = await client.GetAsync("/customers");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var all = await PageAsync("");
        Assert.Equal(1, all.PageNumber);
        Assert.Equal(25, all.PageSize);
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(new[] { first.CustomerNumber, second.CustomerNumber, company.CustomerNumber }.Order(StringComparer.Ordinal),
            all.Items.Select(summary => summary.CustomerNumber));
        Assert.Equal(first.Id, Assert.Single((await SearchAsync(first.CustomerNumber)).Items).Id);
        Assert.Equal(first.Id, Assert.Single((await SearchAsync(first.CustomerNumber[..24])).Items).Id);
        Assert.Equal(2, (await SearchAsync(" Avery Directory ")).TotalCount);
        Assert.Equal(company.Id, Assert.Single((await SearchAsync("Zenith")).Items).Id);
        Assert.Equal(first.Id, Assert.Single((await SearchAsync(first.Contacts.Single(contact => contact.Type == "email").Value)).Items).Id);
        Assert.Equal(first.Id, Assert.Single((await SearchAsync("+33 123456789")).Items).Id);
        Assert.Equal(0, (await SearchAsync("%")).TotalCount);
        Assert.Equal(0, (await SearchAsync(hidden.CustomerNumber)).TotalCount);
        Assert.Equal(0, (await SearchAsync("+33 987654321")).TotalCount);
        Assert.Equal(0, (await SearchAsync($"private-{tag}@example.invalid")).TotalCount);
        foreach (var filter in new[] { "type=LegalEntity", "segment=Corporate", "status=Active", "kycStatus=Verified",
                     "type=LegalEntity&segment=Corporate&status=Active&kycStatus=Verified" })
            Assert.Equal(company.Id, Assert.Single((await PageAsync("?" + filter)).Items).Id);
        Assert.Equal(0, (await PageAsync("?type=LegalEntity&segment=Retail")).TotalCount);
        var page1 = await PageAsync("?sort=name&pageSize=1");
        var page2 = await PageAsync("?sort=name&pageNumber=2&pageSize=1");
        var page3 = await PageAsync("?sort=name&pageNumber=3&pageSize=1");
        var page4 = await PageAsync("?sort=name&pageNumber=4&pageSize=1");
        var tiedIds = new[] { first.Id, second.Id }.OrderBy(id => new System.Data.SqlTypes.SqlGuid(id)).ToArray();
        Assert.Equal(tiedIds[0], Assert.Single(page1.Items).Id);
        Assert.Equal(tiedIds[1], Assert.Single(page2.Items).Id);
        Assert.Equal(company.Id, Assert.Single(page3.Items).Id);
        Assert.Equal(3, page4.TotalCount);
        Assert.Equal(4, page4.PageNumber);
        Assert.Equal(1, page4.PageSize);
        Assert.Empty(page4.Items);
        Assert.Equal(company.Id, Assert.Single((await PageAsync("?sort=name&descending=true&pageSize=1")).Items).Id);
        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=contacts", "type=99" })
        {
            using var invalidResponse = await client.GetAsync("/customers?" + invalid);
            Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
        }
        using var summaryResponse = await client.GetAsync("/customers?sort=name&pageSize=1");
        Assert.True(summaryResponse.Headers.CacheControl?.NoStore == true);
        var summaryJson = await summaryResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(CustomerSummaryProperties,
            summaryJson.GetProperty("items")[0].EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));

        using var created = await client.PostAsJsonAsync("/customers", new
        {
            type = "Individual", segment = "Retail", individual = first.Individual, financial,
            residence = new { street = "1 Test Road", city = "Paris", postalCode = "75001", country = "FR" },
            email = $"created-{tag}@example.invalid", onboardingChannel = "Test", preferredLanguage = "en",
            preferredCommunicationChannel = "email", taxResidencyCountries = (string[])["FR"]
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdJson = await created.Content.ReadFromJsonAsync<JsonElement>();
        var createdId = createdJson.GetProperty("id").GetGuid();
        var createdNumber = createdJson.GetProperty("customerNumber").GetString()!;
        Assert.Equal(0, (await SearchAsync(createdNumber)).TotalCount);
        var grantKey = $"BankingResources:Subjects:{subject}:Read:Customers:3";
        var configuration = app.Services.GetRequiredService<IConfiguration>();
        configuration[grantKey] = createdId.ToString();
        Assert.Equal(createdId, Assert.Single((await SearchAsync(createdNumber)).Items).Id);
        configuration[grantKey] = null;
        Assert.Equal(0, (await SearchAsync(createdNumber)).TotalCount);

        client.DefaultRequestHeaders.Authorization = new("Bearer", otherToken);
        var otherPage = await PageAsync("");
        Assert.Equal(1, otherPage.TotalCount);
        Assert.Equal(hidden.Id, Assert.Single(otherPage.Items).Id);
        Assert.Equal(0, (await SearchAsync(first.CustomerNumber)).TotalCount);
        var noGrantToken = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", noGrantToken);
        var empty = await PageAsync("?pageNumber=2&pageSize=1");
        Assert.Equal(0, empty.TotalCount);
        Assert.Empty(empty.Items);

        Task<Page<CustomerSummary>> SearchAsync(string search) => PageAsync("?search=" + Uri.EscapeDataString(search));

        async Task<Page<CustomerSummary>> PageAsync(string query)
        {
            using var response = await client.GetAsync("/customers" + query);
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new JsonStringEnumConverter());
            return (await response.Content.ReadFromJsonAsync<Page<CustomerSummary>>(options))!;
        }
    }

    [Fact]
    public async Task CustomerWritesRequireSeparateGrantAndRejectCrossResourceTargets()
    {
        var token = (await fixture.TokensAsync("banking-reader", "banking-operator")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var id = fixture.CustomerRoute.Split('/')[2];
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = id,
            [$"BankingResources:Subjects:{subject}:Write:Customers:0"] = Guid.NewGuid().ToString()
        };
        var command = new { Email = "authorized@example.invalid", Phone = (string?)null, ExpectedVersion = 0L };

        await using (var readOnly = await fixture.BankingAppAsync("Customers", resourceSettings: settings))
        {
            using var client = Client(readOnly);
            using var denied = await client.PutAsJsonAsync($"/customers/{id}/contact", command);
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        }

        settings[$"BankingResources:Subjects:{subject}:Write:Customers:0"] = id;
        await using var writable = await fixture.BankingAppAsync("Customers", resourceSettings: settings);
        using var authorized = Client(writable);
        using var other = await authorized.PutAsJsonAsync($"/customers/{Guid.NewGuid()}/contact", command);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        var eligibility = await authorized.GetFromJsonAsync<JsonElement>(fixture.CustomerRoute);
        using var updated = await authorized.PutAsJsonAsync($"/customers/{id}/contact",
            command with { ExpectedVersion = eligibility.GetProperty("version").GetInt64() });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        settings.Remove($"BankingResources:Subjects:{subject}:Read:Customers:0");
        await using var writeOnly = await fixture.BankingAppAsync("Customers", resourceSettings: settings);
        using var writer = Client(writeOnly);
        using var hidden = await writer.GetAsync($"/customers/{id}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        var empty = await writer.GetFromJsonAsync<JsonElement>("/customers");
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        var current = await authorized.GetFromJsonAsync<JsonElement>(fixture.CustomerRoute);
        var next = command with { Email = "write-only@example.invalid", ExpectedVersion = current.GetProperty("version").GetInt64() };
        using var written = await writer.PutAsJsonAsync($"/customers/{id}/contact", next);
        Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        var correlation = written.Headers.GetValues("X-Correlation-ID").Single();
        var auditPath = $"/operations/audit/customers?actor={subject}&correlation={correlation}&entity={id}";
        var records = await authorized.GetFromJsonAsync<JsonElement>(auditPath);
        var record = Assert.Single(records.GetProperty("items").EnumerateArray());
        Assert.Equal(subject, record.GetProperty("actorId").GetString());
        Assert.Equal(id, record.GetProperty("entityId").GetString());
        Assert.Equal("PUT /customers/{id:guid}/contact", record.GetProperty("action").GetString());
        Assert.Equal("succeeded", record.GetProperty("outcome").GetString());
        Assert.NotEqual(record.GetProperty("previousState").GetString(), record.GetProperty("resultingState").GetString());
        Assert.DoesNotContain("write-only@example.invalid", record.ToString(), StringComparison.Ordinal);
        var inaccessibleAudit = await writer.GetFromJsonAsync<JsonElement>(auditPath);
        Assert.Empty(inaccessibleAudit.GetProperty("items").EnumerateArray());

        settings.Remove($"BankingResources:Subjects:{subject}:Write:Customers:0");
        await using var revoked = await fixture.BankingAppAsync("Customers", resourceSettings: settings);
        using var deniedWriter = Client(revoked);
        using var deniedWrite = await deniedWriter.PutAsJsonAsync($"/customers/{id}/contact", next);
        Assert.Equal(HttpStatusCode.NotFound, deniedWrite.StatusCode);

        HttpClient Client(WebApplication app)
        {
            var client = app.GetTestClient();
            client.BaseAddress = new Uri("https://banking.test/");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }
    }

    [Fact]
    public async Task UnauthorizedCustomerReferenceIsRejectedBeforeOpeningComplianceCase()
    {
        var token = (await fixture.TokensAsync("compliance-officer")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var customer = Guid.Parse(fixture.CustomerRoute.Split('/')[2]);
        await using var app = await fixture.BankingAppAsync("Compliance", resourceSettings: new()
        {
            [$"BankingResources:Subjects:{subject}:Write:Customers:0"] = customer.ToString()
        });
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://banking.test/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var command = new { CustomerId = customer, Type = "Onboarding", Jurisdiction = "FR", Reason = "Test",
            ScreeningSource = "Test", DueAtUtc = DateTimeOffset.UtcNow.AddDays(1) };
        using var denied = await client.PostAsJsonAsync("/compliance-cases", command with { CustomerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var created = await client.PostAsJsonAsync("/compliance-cases", command);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var read = await client.GetAsync(created.Headers.Location!);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
    }

    [Fact]
    public async Task RefreshRotatesAndReplayRevokesTheEntireSessionIncludingBankingAccess()
    {
        var original = await fixture.TokensAsync("banking-reader");
        var refresh = original.GetProperty("refresh_token").GetString()!;
        using var rotatedResponse = await fixture.RefreshAsync(refresh);
        var rotated = await rotatedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(rotatedResponse.IsSuccessStatusCode, rotated.ToString());
        Assert.NotEqual(refresh, rotated.GetProperty("refresh_token").GetString());
        using (var client = fixture.Client(rotated.GetProperty("access_token").GetString()))
        using (var profile = await client.GetAsync("/identity/me")) Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var replay = await fixture.RefreshAsync(refresh); Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var family = await fixture.RefreshAsync(rotated.GetProperty("refresh_token").GetString()!);
        Assert.Equal(HttpStatusCode.BadRequest, family.StatusCode);
        await using var bank = await fixture.BankingAppAsync("Customers"); using var api = bank.GetTestClient();
        api.BaseAddress = new Uri("https://banking.test/");
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.GetProperty("access_token").GetString());
        using var rejected = await api.GetAsync(fixture.CustomerRoute); Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var scope = fixture.App.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Assert.True(await database.SecurityAuditLogs.AnyAsync(log => log.Action == "refresh.reuse-detected"));
    }

    [Fact]
    public async Task LogoutAndSessionRevocationEnforceOwnership()
    {
        var owner = await fixture.TokensAsync(); var other = await fixture.TokensAsync();
        var otherJwt = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(other.GetProperty("access_token").GetString());
        var otherSession = otherJwt.Claims.Single(claim => claim.Type == "sid").Value;
        using var ownerClient = fixture.Client(owner.GetProperty("access_token").GetString());
        using var forbidden = await ownerClient.PostAsJsonAsync("/identity/revoke-sessions", new { sessionId = otherSession });
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        using (var otherClient = fixture.Client(other.GetProperty("access_token").GetString()))
        using (var unchanged = await otherClient.GetAsync("/identity/me")) Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        using var logout = await ownerClient.PostAsync("/identity/logout", null); Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var denied = await ownerClient.GetAsync("/identity/me"); Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var refresh = await fixture.RefreshAsync(owner.GetProperty("refresh_token").GetString()!); Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
    }

    [Fact]
    public async Task PasswordResetDoesNotDiscloseTokensAndRevokesSessions()
    {
        var token = await fixture.TokensAsync(); using var client = fixture.Client(token.GetProperty("access_token").GetString());
        var profile = await client.GetFromJsonAsync<JsonElement>("/identity/me"); var email = profile.GetProperty("email").GetString()!;
        using var request = await client.PostAsJsonAsync("/identity/forgot-password", new { email });
        Assert.Equal(HttpStatusCode.Accepted, request.StatusCode); Assert.Equal("", await request.Content.ReadAsStringAsync());
        var reset = fixture.Notifications.Token(email, "reset-password"); var next = IdentityFixture.Password();
        using var resetResponse = await client.PostAsJsonAsync("/identity/reset-password", new { email, token = reset, newPassword = next });
        Assert.Equal(HttpStatusCode.NoContent, resetResponse.StatusCode);
        using var expired = await client.GetAsync("/identity/me"); Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        using var replay = await client.PostAsJsonAsync("/identity/reset-password", new { email, token = reset, newPassword = IdentityFixture.Password() });
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var browser = fixture.Browser(); await IdentityFixture.AddCsrfAsync(browser);
        using var login = await browser.PostAsJsonAsync("/identity/login", new { email, password = next }); Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
    }

    [Fact]
    public async Task PasswordChangeAndRevokeAllInvalidateAccessAndRefreshTokens()
    {
        var (user, password) = await fixture.UserAsync();
        using var browser = fixture.Browser(); await IdentityFixture.AddCsrfAsync(browser);
        using var login = await browser.PostAsJsonAsync("/identity/login", new { user.Email, password }); Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var (code, verifier) = await IdentityFixture.AuthorizeAsync(browser);
        using var response = await browser.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "authorization_code", ["client_id"] = "integration-client", ["redirect_uri"] = "https://client.test/callback", ["code"] = code, ["code_verifier"] = verifier }));
        response.EnsureSuccessStatusCode(); var token = await response.Content.ReadFromJsonAsync<JsonElement>();
        using var client = fixture.Client(token.GetProperty("access_token").GetString());
        using var changed = await client.PostAsJsonAsync("/identity/change-password", new { currentPassword = password, newPassword = IdentityFixture.Password() });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        using var rejected = await fixture.RefreshAsync(token.GetProperty("refresh_token").GetString()!); Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var session = await fixture.TokensAsync(); using var all = fixture.Client(session.GetProperty("access_token").GetString());
        using var revoke = await all.PostAsJsonAsync("/identity/revoke-sessions", new { }); Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        using var denied = await all.GetAsync("/identity/me"); Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task PkceAndRedirectUriAreRequiredAndRateLimitingIsEnforced()
    {
        using var client = fixture.Client();
        using var noPkce = await client.GetAsync("/connect/authorize?client_id=integration-client&redirect_uri=https%3A%2F%2Fclient.test%2Fcallback&response_type=code&scope=openid");
        Assert.False(noPkce.IsSuccessStatusCode);
        if (noPkce.StatusCode == HttpStatusCode.Redirect) Assert.DoesNotContain("code=", noPkce.Headers.Location!.Query, StringComparison.Ordinal);
        using var redirect = await client.GetAsync("/connect/authorize?client_id=integration-client&redirect_uri=https%3A%2F%2Fattacker.test%2Fcallback&response_type=code&scope=openid");
        Assert.Equal(HttpStatusCode.BadRequest, redirect.StatusCode);
        await using var limited = await fixture.CreateIdentityAppAsync(1); using var browser = limited.GetTestClient(); browser.BaseAddress = new Uri("https://identity.test/");
        using var first = await browser.GetAsync("/identity/antiforgery"); Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await browser.GetAsync("/identity/antiforgery"); Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }
}
