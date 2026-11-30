using System.Data.SqlTypes;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.Compliance.Domain;
using BankSphere.Compliance.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task ComplianceDirectoriesIntersectExactReadGrantsWithFiltersAndCustomerScope()
    {
        var customer = Guid.NewGuid();
        var otherCustomer = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var first = Case(customer);
        var tied = Case(customer);
        var assigned = Case(otherCustomer, special: true);
        var unassigned = Case(otherCustomer);
        var hidden = Case(customer);
        await using (var context = new ComplianceDbContext(fixture.Options<ComplianceDbContext>("compliance")))
        {
            context.Cases.AddRange(first, tied, assigned, unassigned, hidden);
            await context.SaveChangesAsync();
        }

        var token = await TokenAsync("compliance-officer");
        var parentOnly = await TokenAsync("compliance-officer");
        var caseOnly = await TokenAsync("compliance-officer");
        var readerOnly = await TokenAsync("banking-reader");
        var subject = new JsonWebToken(token).Subject;
        var parentSubject = new JsonWebToken(parentOnly).Subject;
        var caseSubject = new JsonWebToken(caseOnly).Subject;
        var readerSubject = new JsonWebToken(readerOnly).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{subject}:Read:ComplianceCases:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:ComplianceCases:1"] = tied.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:ComplianceCases:2"] = assigned.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:ComplianceCases:3"] = unassigned.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Write:ComplianceCases:0"] = hidden.Id.ToString(),
            [$"BankingResources:Subjects:{subject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{parentSubject}:Read:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Read:ComplianceCases:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{caseSubject}:Write:Customers:0"] = customer.ToString(),
            [$"BankingResources:Subjects:{readerSubject}:Read:ComplianceCases:0"] = first.Id.ToString(),
            [$"BankingResources:Subjects:{readerSubject}:Read:Customers:0"] = customer.ToString()
        };
        await using var app = await fixture.BankingAppAsync("Compliance", resourceSettings: settings);
        using var client = app.GetTestClient();
        const string directory = "/compliance-cases";
        var scoped = $"/customers/{customer}/compliance-cases";

        await ExpectAsync(directory, HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new("Bearer", readerOnly);
        await ExpectAsync(directory, HttpStatusCode.Forbidden);
        await ExpectAsync(scoped, HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(4, Total(await PageAsync(directory)));
        foreach (var search in new[] { first.Id.ToString("D"), first.Id.ToString("N"), " " + first.CaseNumber[..20] + " " })
            Assert.Equal(first.Id, ItemId(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));
        foreach (var search in new[] { hidden.Id.ToString(), hidden.CaseNumber, "%", "_" })
            Assert.Equal(0, Total(await PageAsync(directory + "?search=" + Uri.EscapeDataString(search))));

        var opened = Uri.EscapeDataString(assigned.OpenedAtUtc.ToString("O"));
        var due = Uri.EscapeDataString(assigned.DueAtUtc.ToString("O"));
        foreach (var filter in new[] { "type=EnhancedDueDiligence", "status=UnderReview", "jurisdiction=de",
                     "risk=High", $"fromUtc={opened}&toUtc={opened}", $"dueFromUtc={due}&dueToUtc={due}",
                     "complianceOfficerId=officer-1" })
            Assert.Equal(assigned.Id, ItemId(await PageAsync(directory + "?" + filter)));
        var summary = Assert.Single((await PageAsync(directory + "?status=UnderReview")).GetProperty("items").EnumerateArray());
        Assert.Equal("officer-1", summary.GetProperty("complianceOfficerId").GetString());
        string[] fields = ["caseNumber", "complianceOfficerId", "customerId", "dueAtUtc", "id",
            "jurisdiction", "openedAtUtc", "risk", "status", "type"];
        Assert.Equal(fields, summary.EnumerateObject().Select(property => property.Name).Order());
        var unassignedSummary = Assert.Single((await PageAsync(directory + $"?search={unassigned.Id}")).GetProperty("items").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, unassignedSummary.GetProperty("complianceOfficerId").ValueKind);

        var sorted = new[] { first.Id, tied.Id }.OrderBy(id => new SqlGuid(id)).ToArray();
        for (var index = 0; index < sorted.Length; index++)
        {
            var page = await PageAsync(scoped + $"?sort=dueDate&descending=false&pageSize=1&pageNumber={index + 1}");
            Assert.Equal(2, Total(page));
            Assert.Equal(index + 1, page.GetProperty("pageNumber").GetInt32());
            Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
            Assert.Equal(sorted[index], ItemId(page));
        }
        Assert.Equal(assigned.Id, ItemId(await PageAsync(directory + "?sort=dueDate&pageSize=1")));
        var beyond = await PageAsync(scoped + "?pageNumber=3&pageSize=1");
        Assert.Equal(2, Total(beyond));
        Assert.Empty(beyond.GetProperty("items").EnumerateArray());
        foreach (var sort in new[] { "date", "caseNumber", "type", "status", "jurisdiction", "risk", "dueDate" })
            Assert.Equal(4, (await PageAsync(directory + "?sort=" + sort)).GetProperty("items").GetArrayLength());

        Assert.Equal(2, Total(await PageAsync(directory + $"?customerId={otherCustomer}")));
        Assert.Equal(2, Total(await PageAsync(scoped + $"?customerId={customer}")));
        Assert.Equal(0, Total(await PageAsync(scoped + $"?customerId={otherCustomer}")));
        await ExpectAsync($"/customers/{otherCustomer}/compliance-cases", HttpStatusCode.NotFound);
        await ExpectAsync($"{directory}/{hidden.Id}", HttpStatusCode.NotFound);
        await ExpectAsync($"{directory}/{first.Id}", HttpStatusCode.OK);

        foreach (var invalid in new[] { "pageNumber=0", "pageSize=101", "sort=source", "status=99", "type=99",
                     "risk=99", "jurisdiction=ZZ", $"customerId={Guid.Empty}", "search=" + new string('A', 101),
                     "complianceOfficerId=%20", "complianceOfficerId=" + new string('A', 251),
                     "fromUtc=2026-01-01T00:00:00%2B01:00", "dueToUtc=2026-01-01T00:00:00%2B01:00",
                     "fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z",
                     "dueFromUtc=2026-01-02T00:00:00Z&dueToUtc=2026-01-01T00:00:00Z" })
            await ExpectAsync(directory + "?" + invalid, HttpStatusCode.BadRequest);

        client.DefaultRequestHeaders.Authorization = new("Bearer", parentOnly);
        Assert.Equal(0, Total(await PageAsync(directory)));
        Assert.Equal(0, Total(await PageAsync(scoped)));
        client.DefaultRequestHeaders.Authorization = new("Bearer", caseOnly);
        Assert.Equal(first.Id, ItemId(await PageAsync(directory)));
        await ExpectAsync(scoped, HttpStatusCode.NotFound);

        ComplianceCase Case(Guid owner, bool special = false)
        {
            var date = special ? now.AddDays(-1) : now;
            var review = ComplianceCase.Open(owner,
                special ? ComplianceCaseType.EnhancedDueDiligence : ComplianceCaseType.Onboarding,
                special ? "DE" : "FR", "Synthetic reason", "Synthetic source", date.AddDays(special ? 4 : 1), date);
            if (special)
            {
                review.BeginReview("officer-1", date);
                review.AttachDocument("Synthetic document", "protected:document", date);
                review.RecordScreening("sanctions", "Synthetic", "protected:screening", false, "Synthetic disposition", "officer-1", date);
                review.AssessRisk(RiskClassification.High, "Synthetic factor", "Synthetic rationale", "officer-1", date);
            }
            return review;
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
