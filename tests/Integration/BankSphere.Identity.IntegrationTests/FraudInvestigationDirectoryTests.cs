using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.FraudInvestigation.Domain;
using BankSphere.FraudInvestigation.Infrastructure;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task MonitoredCaseDiscoveryRequiresAnExplicitCaseReadGrant()
    {
        const int seedIndex = 1999;
        var transactionId = SyntheticDataset.TransactionId(seedIndex);
        var accountIndex = seedIndex % SyntheticDataset.AccountCount;
        var signal = new SuspiciousTransactionDetected(transactionId, SyntheticDataset.AccountId(accountIndex),
            SyntheticDataset.CustomerId(SyntheticDataset.AccountOwner(accountIndex)), 2500, "EUR", "synthetic-test", 85);
        var message = EventEnvelope.Create(Guid.NewGuid(), BankingEvents.SuspiciousTransactionDetected,
            JsonSerializer.Serialize(signal), DateTimeOffset.UtcNow);
        Guid caseId;
        await using (var context = new FraudInvestigationDbContext(fixture.Options<FraudInvestigationDbContext>("fraudinvestigation")))
        {
            await new OpenMonitoredCase(context, TimeProvider.System).HandleAsync(message, default);
            caseId = await context.Cases.Where(value => value.TransactionId == transactionId)
                .Select(value => value.Id).SingleAsync();
        }

        var token = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        var subject = new JsonWebToken(token).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:Transactions:0"] = transactionId.ToString()
        };
        await VerifyAsync(visible: false);
        settings[$"BankingResources:Subjects:{subject}:Read:FraudCases:0"] = caseId.ToString();
        await VerifyAsync(visible: true);

        async Task VerifyAsync(bool visible)
        {
            await using var app = await fixture.BankingAppAsync("FraudInvestigation", resourceSettings: settings);
            using var client = app.GetTestClient();
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            foreach (var path in new[] { $"/investigations?search={caseId}",
                         $"/transactions/{transactionId}/investigations?detectionSource=TransactionMonitoring" })
            {
                var page = await client.GetFromJsonAsync<JsonElement>(path);
                Assert.Equal(visible ? 1 : 0, page.GetProperty("totalCount").GetInt32());
                var items = page.GetProperty("items").EnumerateArray();
                if (visible)
                {
                    var item = Assert.Single(items);
                    Assert.Equal(caseId, item.GetProperty("id").GetGuid());
                    Assert.Equal("TransactionMonitoring", item.GetProperty("detectionSource").GetString());
                }
                else
                    Assert.Empty(items);
            }
        }
    }

    [Fact]
    public async Task FraudDirectorySearchesFiltersAndPagesOnlyExactCaseReadGrants()
    {
        var customer = Guid.NewGuid();
        var account = Guid.NewGuid();
        var transaction = Guid.NewGuid();
        var otherTransaction = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var first = Open(transaction);
        var tied = Open(otherTransaction);
        var review = Open(transaction, special: true);
        var hidden = Open(transaction);
        review.AssignInvestigator("investigator-review", "fraud-team", now);
        review.RequestHumanReview("reviewer-active", "Private review reason", "operator", now);
        await using (var context = new FraudInvestigationDbContext(fixture.Options<FraudInvestigationDbContext>("fraudinvestigation")))
        {
            context.Cases.AddRange(first, tied, review, hidden);
            await context.SaveChangesAsync();
        }

        var token = await TokenAsync("banking-reader");
        var parentOnly = await TokenAsync("banking-reader");
        var caseOnly = await TokenAsync("banking-reader");
        var subject = new JsonWebToken(token).Subject;
        var parentSubject = new JsonWebToken(parentOnly).Subject;
        var caseSubject = new JsonWebToken(caseOnly).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:FraudCases:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:FraudCases:1"] = tied.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:FraudCases:2"] = review.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:FraudCases:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Transactions:0"] = transaction.ToString(),
            [$"BankingResources:Subjects:{parentSubject}:Read:Transactions:0"] = transaction.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Read:FraudCases:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Write:Transactions:0"] = transaction.ToString()
        };
        await using var app = await fixture.BankingAppAsync("FraudInvestigation", resourceSettings: settings);
        using var client = app.GetTestClient();
        const string directory = "/investigations";
        var scoped = $"/transactions/{transaction}/investigations";

        await ExpectAsync(directory, HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new("Bearer", await TokenAsync("banking-operator"));
        await ExpectAsync(directory, HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(3, Total(await PageAsync(directory)));
        foreach (var search in new[] { first.Id.ToString("D"), first.Id.ToString("N"), " " + first.CaseNumber[..20] + " " })
            Assert.Equal(first.Id, ItemId(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));
        Assert.Equal(2, Total(await PageAsync(directory + $"?search={transaction}")));
        foreach (var search in new[] { hidden.Id.ToString(), hidden.CaseNumber, "%", "_" })
            Assert.Equal(0, Total(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));

        var timestamp = Uri.EscapeDataString(review.CreatedAtUtc.ToString("O"));
        foreach (var filter in new[] { "status=AwaitingHumanReview", "severity=High", "priority=2",
                     "caseType=Anomaly", "detectionSource=Special", "riskLevel=High",
                     "assignedInvestigatorId=investigator-review", "reviewerId=reviewer-active",
                     $"fromUtc={timestamp}&toUtc={timestamp}" })
            Assert.Equal(review.Id, ItemId(await PageAsync(directory + "?" + filter)));
        Assert.Equal(3, Total(await PageAsync(directory + $"?customerId={customer}&accountId={account}")));
        Assert.Equal(0, Total(await PageAsync(directory + $"?customerId={Guid.NewGuid()}")));
        Assert.Equal(0, Total(await PageAsync(directory + $"?accountId={Guid.NewGuid()}")));
        Assert.Equal(2, Total(await PageAsync(directory + $"?transactionId={transaction}")));
        Assert.Equal(2, Total(await PageAsync(scoped)));
        Assert.Equal(0, Total(await PageAsync(scoped + $"?transactionId={otherTransaction}")));
        await ExpectAsync($"/transactions/{otherTransaction}/investigations", HttpStatusCode.NotFound);
        await ExpectAsync($"{directory}/{hidden.Id}", HttpStatusCode.NotFound);

        var summary = Assert.Single((await PageAsync(scoped + "?reviewerId=reviewer-active")).GetProperty("items").EnumerateArray());
        Assert.Equal("reviewer-active", summary.GetProperty("pendingReviewerId").GetString());
        Assert.Equal("fraud-team", summary.GetProperty("assignedTeamId").GetString());
        string[] fields = ["accountId", "assignedInvestigatorId", "assignedTeamId", "caseNumber", "caseType", "createdAtUtc",
            "customerId", "detectionSource", "id", "pendingReviewerId", "priority", "reviewDueAtUtc", "riskLevel", "riskScore",
            "severity", "status", "transactionId"];
        Assert.Equal(fields, summary.EnumerateObject().Select(property => property.Name).Order());

        var sorted = new[] { first.Id, tied.Id }.OrderBy(id => new SqlGuid(id)).ToArray();
        for (var index = 0; index < sorted.Length; index++)
        {
            var page = await PageAsync(directory + $"?sort=priority&descending=false&pageSize=1&pageNumber={index + 1}");
            Assert.Equal(3, Total(page));
            Assert.Equal(index + 1, page.GetProperty("pageNumber").GetInt32());
            Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
            Assert.Equal(sorted[index], ItemId(page));
        }
        Assert.Equal(review.Id, ItemId(await PageAsync(directory + "?sort=riskScore&pageSize=1")));
        var beyond = await PageAsync(directory + "?pageNumber=4&pageSize=1");
        Assert.Equal(3, Total(beyond));
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        foreach (var sort in new[] { "date", "caseNumber", "status", "severity", "reviewDueAtUtc" })
            Assert.Equal(3, (await PageAsync(directory + "?sort=" + sort)).GetProperty("items").GetArrayLength());

        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=source", "priority=0", "priority=6",
                     "status=99", "severity=99", $"transactionId={Guid.Empty}", "search=" + new string('A', 101),
                     "caseType=" + new string('A', 251), "reviewerId=%20", "fromUtc=2026-01-01T00:00:00%2B01:00",
                     "fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z" })
            await ExpectAsync(directory + "?" + invalid, HttpStatusCode.BadRequest);

        client.DefaultRequestHeaders.Authorization = new("Bearer", parentOnly);
        Assert.Equal(0, Total(await PageAsync(directory)));
        Assert.Equal(0, Total(await PageAsync(scoped)));
        client.DefaultRequestHeaders.Authorization = new("Bearer", caseOnly);
        Assert.Equal(first.Id, ItemId(await PageAsync(directory)));
        await ExpectAsync(scoped, HttpStatusCode.NotFound);

        FraudCase Open(Guid transactionId, bool special = false)
        {
            var date = special ? now.AddDays(-1) : now;
            return FraudCase.OpenInvestigation(customer, account, transactionId, special ? "Anomaly" : "Card",
                Guid.NewGuid().ToString("N"), special ? FraudSeverity.High : FraudSeverity.Low, special ? 2 : 1,
                special ? "Special" : "Manual", date, special ? 80 : 10, special ? "High" : "Low",
                "Private description", new(1, new("EUR")), new(1, new("EUR")), "operator", date.AddDays(2), date);
        }

        async Task<string> TokenAsync(string role) =>
            (await fixture.TokensAsync(role)).GetProperty("access_token").GetString()!;
        async Task<JsonElement> PageAsync(string path)
        {
            using var response = await client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.True(response.Headers.CacheControl?.NoStore == true);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        async Task ExpectAsync(string path, HttpStatusCode expected)
        {
            using var response = await client.GetAsync(path);
            Assert.Equal(expected, response.StatusCode);
        }
        static int Total(JsonElement page) => page.GetProperty("totalCount").GetInt32();
        static Guid ItemId(JsonElement page) => Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();
    }
}
