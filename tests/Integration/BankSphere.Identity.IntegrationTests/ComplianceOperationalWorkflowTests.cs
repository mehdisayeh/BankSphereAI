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
    public async Task ComplianceWorkflowPersistsScopedScreeningEvidenceAndDecisionHistory()
    {
        var now = DateTimeOffset.UtcNow;
        var item = ComplianceCase.Open(Guid.NewGuid(), ComplianceCaseType.PeriodicKyc, "FR", "Periodic review",
            "internal registry", now.AddDays(1), now);
        await using (var context = new ComplianceDbContext(fixture.Options<ComplianceDbContext>("compliance")))
        {
            context.Cases.Add(item);
            await context.SaveChangesAsync();
        }

        var writer = await TokenAsync("compliance-officer");
        var reader = await TokenAsync("compliance-officer");
        var operatorToken = await TokenAsync("banking-operator");
        var writerId = new JsonWebToken(writer).Subject;
        var readerId = new JsonWebToken(reader).Subject;
        var operatorId = new JsonWebToken(operatorToken).Subject;
        var settings = new Dictionary<string, string?>
        {
            [$"BankingResources:Subjects:{writerId}:Write:ComplianceCases:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{readerId}:Read:ComplianceCases:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{readerId}:Write:Customers:0"] = item.CustomerId.ToString(),
            [$"BankingResources:Subjects:{operatorId}:Write:ComplianceCases:0"] = item.Id.ToString()
        };
        await using var app = await fixture.BankingAppAsync("Compliance", resourceSettings: settings);
        using var client = app.GetTestClient();
        var path = $"/compliance-cases/{item.Id}";
        var version = item.Version;
        var start = new { expectedVersion = version };

        Use(reader);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path + "/review-start", start)).StatusCode);
        Use(operatorToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/review-start", start)).StatusCode);

        Use(writer);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        await Post("review-start", start);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/review-start", start)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/decisions",
            new { approved = true, rationale = "Premature", expectedVersion = version })).StatusCode);
        await Post("evidence-requests", new { reason = "Identity document required", expectedVersion = version });
        const string reference = "protected:compliance-test";
        await Post("documents", new { type = "identity", protectedReference = reference, expectedVersion = version });
        await Post("review-start", new { expectedVersion = version });
        await Post("screenings", new { type = "sanctions", source = "manual", protectedReference = reference,
            match = false, disposition = "Clear", expectedVersion = version });
        await Post("kyc-reviews", new { findings = "Identity verified", evidenceReference = reference,
            nextReviewAtUtc = now.AddYears(1), expectedVersion = version });
        await Post("risk-assessments", new { risk = "High", code = "review", rationale = "Manual risk review", expectedVersion = version });
        await Post("due-diligence", new { enhanced = false, reason = "Initial review", sourceOfFunds = "Salary",
            evidenceReference = reference, expectedVersion = version });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/decisions",
            new { approved = true, rationale = "EDD outstanding", expectedVersion = version })).StatusCode);
        await Post("due-diligence", new { enhanced = true, reason = "High risk follow-up", sourceOfFunds = "Salary verified",
            evidenceReference = reference, expectedVersion = version });
        await Post("decisions", new { approved = true, rationale = "Evidence verified", expectedVersion = version });
        await Post("closure", new { expectedVersion = version });

        Use(reader);
        var details = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Closed", details.GetProperty("status").GetString());
        Assert.Equal("Approved", details.GetProperty("decision").GetString());
        Assert.Equal("Evidence verified", details.GetProperty("rationale").GetString());
        Assert.Equal(writerId, details.GetProperty("complianceOfficerId").GetString());
        Assert.Equal(writerId, Assert.Single(details.GetProperty("documents").EnumerateArray()).GetProperty("actor").GetString());
        Assert.Single(details.GetProperty("screenings").EnumerateArray());
        Assert.Equal(5, details.GetProperty("reviewHistory").GetArrayLength());

        async Task<string> TokenAsync(string role) => (await fixture.TokensAsync(role)).GetProperty("access_token").GetString()!;
        void Use(string token) => client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        async Task Post(string action, object body)
        {
            using var response = await client.PostAsJsonAsync(path + "/" + action, body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            version = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt64();
        }
    }
}
