using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.FraudInvestigation.Domain;
using BankSphere.FraudInvestigation.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task FraudWorkflowRequiresIndependentGrantsAndPersistsVersionedTimeline()
    {
        var now = DateTimeOffset.UtcNow;
        var item = FraudCase.OpenInvestigation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Card", "WORKFLOW",
            FraudSeverity.Low, 1, "test", now, 5, "Low", "Synthetic", new(1, new("EUR")), new(1, new("EUR")),
            "reporter", now.AddDays(1), now);
        await using (var context = new FraudInvestigationDbContext(fixture.Options<FraudInvestigationDbContext>("fraudinvestigation")))
        {
            context.Cases.Add(item);
            await context.SaveChangesAsync();
        }

        var writer = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        var reader = (await fixture.TokensAsync("banking-reader")).GetProperty("access_token").GetString()!;
        var reviewer = (await fixture.TokensAsync("fraud-reviewer")).GetProperty("access_token").GetString()!;
        var reviewerId = new JsonWebToken(reviewer).Subject;
        var writerId = new JsonWebToken(writer).Subject;
        var readerId = new JsonWebToken(reader).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{writerId}:Write:FraudCases:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{readerId}:Read:FraudCases:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{reviewerId}:Write:FraudCases:0"] = item.Id.ToString()
        };
        await using var app = await fixture.BankingAppAsync("FraudInvestigation", resourceSettings: settings);
        using var client = app.GetTestClient();
        var path = $"/investigations/{item.Id}";
        var assignment = new { investigator = "investigator", team = "fraud", reason = "Initial triage", expectedVersion = item.Version };
        client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/assignments", assignment)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", writer);
        var assigned = await client.PostAsJsonAsync(path + "/assignments", assignment);
        assigned.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/assignments", assignment)).StatusCode);
        var version = (await assigned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/closure",
            new { reason = "Premature closure", expectedVersion = version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path + "/timeline")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        var page = await client.GetFromJsonAsync<JsonElement>(path + "/timeline?pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        var entry = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("assignment", entry.GetProperty("kind").GetString());
        Assert.Equal(writerId, entry.GetProperty("detail").GetProperty("actor").GetString());

        client.DefaultRequestHeaders.Authorization = new("Bearer", writer);
        await Post("assignments", new { investigator = "next", team = "fraud", reason = "Handoff", expectedVersion = version });
        await Post("notes", new { content = "Triage complete", visibility = "internal", expectedVersion = version });
        await Post("escalation", new { reason = "Needs review", expectedVersion = version });
        const string reference = "protected:fraud-test";
        await Post("evidence", new { type = "statement", source = "test", description = "Synthetic evidence",
            reference, sha256 = new string('A', 64), expectedVersion = version });
        await Post("reviews", new { reviewer = reviewerId, reason = "Independent review", expectedVersion = version });
        var decision = new { classification = "FalsePositive", rationale = "Evidence verified", evidenceReference = reference, expectedVersion = version };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/decisions", decision)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", reviewer);
        await Post("decisions", decision);

        client.DefaultRequestHeaders.Authorization = new("Bearer", writer);
        await Post("resolution", new { code = "FalsePositive", summary = "Resolved after review", expectedVersion = version });
        await Post("closure", new { reason = "Review complete", expectedVersion = version });
        await Post("reopening", new { reason = "New evidence", expectedVersion = version });
        await Post("reviews", new { reviewer = reviewerId, reason = "Review after reopening", expectedVersion = version });
        client.DefaultRequestHeaders.Authorization = new("Bearer", reviewer);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "/decisions",
            new { rationale = "Missing classification", evidenceReference = reference, expectedVersion = version })).StatusCode);
        await Post("decisions", new { classification = "FalsePositive", rationale = "Second review",
            evidenceReference = reference, expectedVersion = version });

        client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        var details = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Investigating", details.GetProperty("status").GetString());
        Assert.Equal("next", details.GetProperty("assignedInvestigatorId").GetString());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("investigationClosedAtUtc").ValueKind);
        var timeline = await client.GetFromJsonAsync<JsonElement>(path + "/timeline?pageSize=2");
        Assert.Equal(2, timeline.GetProperty("items").GetArrayLength());
        Assert.True(timeline.GetProperty("totalCount").GetInt32() > 2);

        async Task Post(string action, object body)
        {
            using var response = await client.PostAsJsonAsync(path + "/" + action, body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(result.TryGetProperty("evidence", out _));
            Assert.False(result.TryGetProperty("humanReviews", out _));
            version = result.GetProperty("version").GetInt64();
        }
    }
}
