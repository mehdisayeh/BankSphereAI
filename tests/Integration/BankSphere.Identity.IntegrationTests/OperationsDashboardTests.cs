using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.Transactions.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Theory]
    [InlineData("Customers", "customers", "banking-reader", "Customers", 0, "onboarded")]
    [InlineData("Accounts", "accounts", "banking-reader", "Accounts", 1, "opened")]
    [InlineData("FraudInvestigation", "fraud", "fraud-reviewer", "FraudCases", 2, "created")]
    [InlineData("CreditAssessment", "credit", "credit-officer", "CreditApplications", 3, "latestSubmission")]
    [InlineData("Compliance", "compliance", "compliance-officer", "ComplianceCases", 4, "opened")]
    public async Task DashboardCountsOnlyExactReadGrants(string service, string section, string role,
        string resource, int fixtureRoute, string trend)
    {
        string[] routes = [fixture.CustomerRoute, fixture.AccountRoute, fixture.FraudRoute, fixture.CreditRoute, fixture.ComplianceRoute];
        var id = routes[fixtureRoute].Split('/')[2];
        string[] roles = role == "fraud-reviewer" ? [role, "banking-reader"] : [role];
        var token = await DashboardTokenAsync(roles);
        var writeOnly = await DashboardTokenAsync(roles);
        var subject = new JsonWebToken(token).Subject;
        var writer = new JsonWebToken(writeOnly).Subject;
        await using var app = await fixture.BankingAppAsync(service, resourceSettings: new()
        {
            [$"BankingResources:Subjects:{subject}:Read:{resource}:0"] = id,
            [$"BankingResources:Subjects:{writer}:Write:{resource}:0"] = id
        });
        using var client = app.GetTestClient();
        var path = "/operations/dashboard/" + section + "?interval=week";
        using var anonymous = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var granted = await DashboardJsonAsync(client, path);
        Assert.Equal(1, Metric(granted, "snapshot", "total"));
        var points = granted.GetProperty("period").GetProperty(trend).EnumerateArray().ToArray();
        Assert.Equal(fixtureRoute == 3 ? 0 : 1, points.Sum(point => point.GetProperty("value").GetInt32()));
        Assert.Equal("UTC", granted.GetProperty("window").GetProperty("timeZone").GetString());

        client.DefaultRequestHeaders.Authorization = new("Bearer", writeOnly);
        var empty = await DashboardJsonAsync(client, path);
        Assert.Equal(0, Metric(empty, "snapshot", "total"));
        Assert.All(empty.GetProperty("period").GetProperty(trend).EnumerateArray(),
            point => Assert.Equal(0, point.GetProperty("value").GetInt32()));
        using var invalid = await client.GetAsync("/operations/dashboard/" + section + "?interval=hour");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task MonitoringProjectionJoinsOutOfOrderEventsOnceAndScopesAlertAndCaseDiscovery()
    {
        var customer = Guid.Parse(fixture.CustomerRoute.Split('/')[2]);
        var account = Guid.Parse(fixture.AccountRoute.Split('/')[2]);
        var transaction = Guid.NewGuid();
        var hiddenTransaction = Guid.NewGuid();
        var caseId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        var alert = Detection(transaction);
        var hidden = Detection(hiddenTransaction);
        var outcome = EventEnvelope.Create(Guid.NewGuid(), BankingEvents.FraudInvestigationCreated,
            JsonSerializer.Serialize(new FraudInvestigationCreated(caseId, transaction, "High", "High")), now.AddSeconds(1), alert);
        foreach (var message in new[] { outcome, outcome, alert, alert, hidden })
        {
            await using var context = new TransactionsDbContext(fixture.Options<TransactionsDbContext>("transactions"));
            await new MonitoringProjection(context).HandleAsync(message, default);
        }

        var token = await DashboardTokenAsync("banking-reader", "fraud-reviewer");
        var restricted = await DashboardTokenAsync("banking-reader", "fraud-reviewer");
        var reader = await DashboardTokenAsync("banking-reader");
        var subject = new JsonWebToken(token).Subject;
        var restrictedSubject = new JsonWebToken(restricted).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:Accounts:0"] = account.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:0"] = transaction.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:FraudCases:0"] = caseId.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:Transactions:0"] = hiddenTransaction.ToString(),
            [$"BankingResources:Subjects:{restrictedSubject}:Read:Accounts:0"] = account.ToString(),
            [$"BankingResources:Subjects:{restrictedSubject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{restrictedSubject}:Read:Transactions:0"] = transaction.ToString()
        };
        var brokerHealthy = true;
        await using var app = await fixture.BankingAppAsync("Transactions", resourceSettings: settings,
            configureServices: services => services.AddHealthChecks().AddCheck("rabbitmq",
                () => brokerHealthy ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy()));
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        const string dashboard = "/operations/dashboard/monitoring";
        using var unavailable = await client.GetAsync(dashboard);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(0, Metric(await DashboardJsonAsync(client, "/operations/dashboard/transactions"),
            "snapshot", "total"));
        // Enable the read endpoint after startup. Projection delivery is exercised directly above against SQL.
        app.Configuration["ConnectionStrings:rabbitmq"] = "amqp://fixture";
        var section = await DashboardJsonAsync(client, dashboard);
        Assert.Equal(1, Metric(section, "period", "suspiciousTransactions"));
        Assert.Equal("observedEvents", section.GetProperty("coverage").GetProperty("status").GetString());
        brokerHealthy = false;
        var partial = await DashboardJsonAsync(client, dashboard);
        Assert.Equal("sourceUnavailable", partial.GetProperty("coverage").GetProperty("status").GetString());
        Assert.Single(partial.GetProperty("period").GetProperty("detections").EnumerateArray());
        var horizon = Uri.EscapeDataString(now.AddDays(-1).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        using var emptyDuringOutage = await client.GetAsync(dashboard + "?toUtc=" + horizon);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, emptyDuringOutage.StatusCode);
        var page = await DashboardJsonAsync(client, $"/monitoring/alerts?transactionId={transaction}&sort=riskScore");
        Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(alert.Id, item.GetProperty("id").GetGuid());
        Assert.Equal("InvestigationCreated", item.GetProperty("processingStatus").GetString());
        var link = Assert.Single(item.GetProperty("investigations").EnumerateArray());
        Assert.Equal(caseId, link.GetProperty("caseId").GetGuid());
        Assert.Equal("High", link.GetProperty("severity").GetString());
        using var missing = await client.GetAsync($"/monitoring/alerts/{hidden.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", restricted);
        var redacted = await DashboardJsonAsync(client, $"/monitoring/alerts/{alert.Id}");
        Assert.Empty(redacted.GetProperty("investigations").EnumerateArray());
        Assert.Equal("Detected", redacted.GetProperty("processingStatus").GetString());
        client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        using var forbidden = await client.GetAsync(dashboard);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        EventEnvelope Detection(Guid id) => EventEnvelope.Create(Guid.NewGuid(), BankingEvents.SuspiciousTransactionDetected,
            JsonSerializer.Serialize(new SuspiciousTransactionDetected(id, account, customer, 10000, "EUR", "HIGH_VALUE", 82)), now);
    }

    private async Task<string> DashboardTokenAsync(params string[] roles) =>
        (await fixture.TokensAsync(roles)).GetProperty("access_token").GetString()!;

    private static async Task<JsonElement> DashboardJsonAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static int Metric(JsonElement section, string group, string key) =>
        Assert.Single(section.GetProperty(group).GetProperty(key).EnumerateArray()).GetProperty("value").GetInt32();
}
