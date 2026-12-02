using System.Net;
using System.Net.Http.Json;
using BankSphere.Customers.Application;
using BankSphere.Customers.Domain;
using BankSphere.Customers.Infrastructure;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task CustomerCreateRetainsCommittedLocationAndCannotReconcileAcrossSubjects()
    {
        var owner = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        var other = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        await using var app = await fixture.BankingAppAsync("Customers");
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://customers.test/");
        client.DefaultRequestHeaders.Authorization = new("Bearer", owner);
        var key = Guid.NewGuid().ToString("N");
        var customer = new CreateCustomer(CustomerType.Individual, CustomerSegment.Retail,
            new("Synthetic", "Reconciliation", null, new(1990, 1, 1), "Paris", "FR", "FR"), null,
            new("Tester", EmploymentStatus.Employed, null, null, "Test", "Salary", "Savings", "Salary"),
            new("1 Test Street", "Paris", null, "75001", "FR"), $"customer-{key}@example.invalid", null, "Test", "en", "email",
            ["FR"], []);

        var results = await Task.WhenAll(SubmitAsync(customer), SubmitAsync(customer));
        using var first = results[0];
        using var second = results[1];
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(first.Headers.Location, second.Headers.Location);
        Assert.StartsWith("/customers/", first.Headers.Location?.OriginalString);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        var id = Guid.Parse(first.Headers.Location!.OriginalString.Split('/')[2]);
        await using var verify = new CustomersDbContext(fixture.Options<CustomersDbContext>("customers"));
        Assert.Equal(1, await verify.Customers.CountAsync(row => row.Contacts.Any(contact => contact.Value == customer.Email)));
        var stored = await verify.Set<MutationOutcome>().SingleAsync(outcome => outcome.Location == $"/customers/{id}");
        Assert.Equal(201, stored.StatusCode);
        var audit = await verify.Set<OperationalAuditEntry>().SingleAsync(item => item.EntityId == id);
        Assert.Equal("POST /customers", audit.Action);
        Assert.Null(audit.PreviousState);
        Assert.Equal("succeeded", audit.Outcome);

        using var mismatch = await SubmitAsync(customer with { PreferredLanguage = "fr" }, reconcile: true);
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", other);
        using var crossSubject = await SubmitAsync(customer, reconcile: true);
        Assert.Equal(HttpStatusCode.NotFound, crossSubject.StatusCode);
        Assert.Equal(1, await verify.Set<OperationalAuditEntry>().CountAsync(item => item.EntityId == id));

        async Task<HttpResponseMessage> SubmitAsync(CreateCustomer command, bool reconcile = false)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/customers") { Content = JsonContent.Create(command) };
            request.Headers.Add("Idempotency-Key", key);
            if (reconcile) request.Headers.Add("Idempotency-Reconcile", "true");
            return await client.SendAsync(request);
        }
    }

    [Fact]
    public async Task AccountReferenceDataSeparatesConfiguredProductsFromUnavailableBranches()
    {
        var reader = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        await using var app = await fixture.BankingAppAsync("Accounts", resourceSettings: new()
        {
            ["BankingCatalogs:AccountProducts:0:Code"] = "TEST-CURRENT",
            ["BankingCatalogs:AccountProducts:0:Name"] = "Integration fixture",
            ["BankingCatalogs:AccountProducts:0:Type"] = "Current",
            ["BankingCatalogs:AccountProducts:0:Currency"] = "EUR"
        });
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://accounts.test/");
        using var anonymous = await client.GetAsync("/reference-data/accounts");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        using var authorized = await client.GetAsync("/reference-data/accounts");
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        var data = await ReadAsync(authorized);
        Assert.Contains(data.GetProperty("accountTypes").EnumerateArray(), value => value.GetString() == "Current");
        Assert.Contains(data.GetProperty("currencies").EnumerateArray(), value =>
            value.GetProperty("code").GetString() == "JPY" && value.GetProperty("fractionDigits").GetInt32() == 0);
        var product = data.GetProperty("products");
        Assert.Equal("configured", product.GetProperty("source").GetString());
        Assert.Equal("TEST-CURRENT", Assert.Single(product.GetProperty("values").EnumerateArray()).GetProperty("code").GetString());
        var branches = data.GetProperty("branches");
        Assert.Equal("unavailable", branches.GetProperty("source").GetString());
        Assert.Empty(branches.GetProperty("values").EnumerateArray());
    }
}
