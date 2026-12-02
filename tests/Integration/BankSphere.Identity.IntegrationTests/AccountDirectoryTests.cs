using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BankSphere.Accounts.Application;
using BankSphere.Accounts.Domain;
using BankSphere.Accounts.Infrastructure;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    private static readonly string[] AccountSummaryProperties =
        ["accountNumber", "bic", "currency", "customerOwnershipType", "iban", "id", "productCode", "productName", "status", "type", "version"];

    [Fact]
    public async Task AccountDirectoryRestrictsSqlSearchAndPaginationByAccountGrantsAndCurrentOwnership()
    {
        var now = DateTimeOffset.UtcNow;
        var customer = Guid.Parse(fixture.CustomerRoute.Split('/')[2]);
        var otherCustomer = Guid.NewGuid();
        var missingCustomer = Guid.NewGuid();
        var tag = Guid.NewGuid().ToString("N");
        var current = "CUR-" + tag;
        var savings = "SAV-" + tag;
        var primary = Open(customer, AccountType.Current, current, "EUR");
        primary.AssignBankIdentifiers(new("GB82WEST12345698765432"), "WESTGB2L", now);
        var joint = Open(otherCustomer, AccountType.Savings, savings, "USD");
        joint.AddAuthorizedOwner(customer, OwnershipType.Joint, now);
        joint.ActivateAccount(new(true, true, now, "synthetic"), "fixture", now);
        var unrelated = Open(otherCustomer, AccountType.Current, current, "GBP");
        unrelated.AddAuthorizedOwner(customer, OwnershipType.Authorized, now.AddDays(1));
        var hidden = Open(customer, AccountType.Business, "PRIVATE-" + tag, "CHF");
        hidden.AssignBankIdentifiers(new("DE89370400440532013000"), "COBADEFF", now);

        await using (var context = new AccountsDbContext(fixture.Options<AccountsDbContext>("accounts")))
        {
            context.Accounts.AddRange(primary, joint, unrelated, hidden);
            await context.SaveChangesAsync();
        }

        var token = (await fixture.TokensAsync("banking-reader", "banking-operator")).GetProperty("access_token").GetString()!;
        var accountOnlyToken = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        var customerOnlyToken = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var accountOnly = new JsonWebToken(accountOnlyToken).Subject;
        var customerOnly = new JsonWebToken(customerOnlyToken).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:Accounts:0"] = primary.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Accounts:1"] = joint.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Accounts:2"] = unrelated.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:Accounts:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:1"] = missingCustomer.ToString(),
            [$"BankingResources:Subjects:{accountOnly}:Read:Accounts:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{accountOnly}:Write:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{customerOnly}:Read:Customers:0"] = customer.ToString()
        };
        await using var customersApp = await fixture.BankingAppAsync("Customers", resourceSettings: settings);
        await using var accountsApp = await fixture.BankingAppAsync("Accounts", resourceSettings: settings,
            customersServer: customersApp.GetTestServer());
        using var client = accountsApp.GetTestClient();
        client.BaseAddress = new Uri("https://accounts.test/");
        var scoped = $"/customers/{customer}/accounts";

        await ExpectStatusAsync("/accounts", HttpStatusCode.Unauthorized);
        await ExpectStatusAsync(scoped, HttpStatusCode.Unauthorized);
        var operatorOnly = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", operatorOnly);
        await ExpectStatusAsync("/accounts", HttpStatusCode.Forbidden);
        await ExpectStatusAsync(scoped, HttpStatusCode.Forbidden);

        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var all = await PageAsync("/accounts");
        Assert.Equal(1, all.PageNumber);
        Assert.Equal(25, all.PageSize);
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(new[] { primary.AccountNumber, joint.AccountNumber, unrelated.AccountNumber }.Order(StringComparer.Ordinal),
            all.Items.Select(account => account.AccountNumber));
        Assert.All(all.Items, summary => Assert.Null(summary.CustomerOwnershipType));
        foreach (var identifier in new[] { primary.AccountNumber, primary.AccountNumber[..24], primary.Id.ToString(),
                     "gb82 west 1234 5698 7654 32", "westgb2l" })
            Assert.Equal(primary.Id, Assert.Single((await PageAsync("/accounts?search=" + Uri.EscapeDataString(identifier))).Items).Id);
        foreach (var identifier in new[] { hidden.AccountNumber, hidden.Id.ToString(), "DE89370400440532013000", "COBADEFF", "%" })
            Assert.Equal(0, (await PageAsync("/accounts?search=" + Uri.EscapeDataString(identifier))).TotalCount);

        foreach (var filter in new[] { "type=Savings", "productCode=" + savings, "currency=usd", "status=Active",
                     $"type=Savings&productCode={savings}&currency=USD&status=Active" })
            Assert.Equal(joint.Id, Assert.Single((await PageAsync("/accounts?" + filter)).Items).Id);
        Assert.Equal(0, (await PageAsync("/accounts?type=Savings&currency=EUR")).TotalCount);
        Assert.Equal(joint.Id, Assert.Single((await PageAsync("/accounts?sort=currency&descending=true&pageSize=1")).Items).Id);
        foreach (var sort in new[] { "type", "status", "openedAt" })
            Assert.Equal(3, (await PageAsync("/accounts?sort=" + sort)).Items.Count);
        var tied = new[] { primary.Id, unrelated.Id }.OrderBy(id => new SqlGuid(id)).ToArray();
        for (var index = 0; index < tied.Length; index++)
        {
            var page = await PageAsync($"/accounts?sort=productCode&pageSize=1&pageNumber={index + 1}");
            Assert.Equal(3, page.TotalCount);
            Assert.Equal(tied[index], Assert.Single(page.Items).Id);
        }
        Assert.Equal(joint.Id, Assert.Single((await PageAsync("/accounts?sort=productCode&descending=true&pageSize=1")).Items).Id);
        var beyond = await PageAsync("/accounts?pageNumber=4&pageSize=1");
        Assert.Equal(3, beyond.TotalCount);
        Assert.Equal(4, beyond.PageNumber);
        Assert.Equal(1, beyond.PageSize);
        Assert.Empty(beyond.Items);
        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=balance", "type=99", "status=99", "currency=ZZZ",
                     "search=" + new string('A', 65), "productCode=" + new string('A', 251) })
            await ExpectStatusAsync("/accounts?" + invalid, HttpStatusCode.BadRequest);

        var owned = await PageAsync(scoped);
        Assert.Equal(2, owned.TotalCount);
        Assert.Equal(OwnershipType.Primary, owned.Items.Single(item => item.Id == primary.Id).CustomerOwnershipType);
        Assert.Equal(OwnershipType.Joint, owned.Items.Single(item => item.Id == joint.Id).CustomerOwnershipType);
        Assert.Equal("GB82WEST12345698765432", owned.Items.Single(item => item.Id == primary.Id).Iban);
        Assert.Equal(joint.Id, Assert.Single((await PageAsync(scoped + "?status=Active&pageSize=1")).Items).Id);
        Assert.Equal(0, (await PageAsync(scoped + "?search=" + hidden.Id)).TotalCount);
        Assert.Equal(0, (await PageAsync(scoped + "?search=" + unrelated.Id)).TotalCount);
        await ExpectStatusAsync($"/customers/{missingCustomer}/accounts", HttpStatusCode.NotFound);
        await ExpectStatusAsync($"/customers/{otherCustomer}/accounts", HttpStatusCode.NotFound);

        using var summaryResponse = await client.GetAsync(scoped + "?pageSize=1");
        Assert.True(summaryResponse.Headers.CacheControl?.NoStore == true);
        var json = await summaryResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(AccountSummaryProperties, json.GetProperty("items")[0].EnumerateObject()
            .Select(property => property.Name).Order(StringComparer.Ordinal));

        var customerGrantKey = $"BankingResources:Subjects:{subject}:Read:Customers:0";
        customersApp.Services.GetRequiredService<IConfiguration>()[customerGrantKey] = null;
        await ExpectStatusAsync(scoped, HttpStatusCode.NotFound);

        client.DefaultRequestHeaders.Authorization = new("Bearer", accountOnlyToken);
        Assert.Equal(hidden.Id, Assert.Single((await PageAsync("/accounts")).Items).Id);
        await ExpectStatusAsync(scoped, HttpStatusCode.NotFound);
        client.DefaultRequestHeaders.Authorization = new("Bearer", customerOnlyToken);
        Assert.Equal(0, (await PageAsync(scoped)).TotalCount);
        Assert.Equal(0, (await PageAsync("/accounts")).TotalCount);

        BankAccount Open(Guid owner, AccountType type, string product, string code)
        {
            var currency = new Currency(code);
            return BankAccount.OpenAccount(owner, type, product, product, currency, "FIXTURE", "Directory",
                new(100, currency), new(200, currency), "fixture", now);
        }

        async Task<Page<AccountSummary>> PageAsync(string path)
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new JsonStringEnumConverter());
            return (await response.Content.ReadFromJsonAsync<Page<AccountSummary>>(options))!;
        }

        async Task ExpectStatusAsync(string path, HttpStatusCode expected)
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(expected, response.StatusCode);
        }
    }
}
