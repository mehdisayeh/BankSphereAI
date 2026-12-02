using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.CreditAssessment.Domain;
using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace BankSphere.Identity.IntegrationTests;

public sealed partial class AuthenticationTests
{
    [Fact]
    public async Task CreditWorkflowPersistsAssessmentAndIndependentHumanDecision()
    {
        var now = DateTimeOffset.UtcNow;
        Money Eur(decimal amount) => new(amount, new("EUR"));
        var item = CreditApplication.CreateDraftApplication(Guid.NewGuid(), "test", "Synthetic", Eur(1000), 12,
            "test", new("Employed", Eur(3000), Eur(500), Eur(100), Eur(600)), now);
        const string evidence = "protected:salary";
        item.AddIncomeSource("salary", Eur(3000), evidence, now);
        item.AttachDocument("income", evidence, now);
        item.SubmitApplication(now);
        await using (var context = new CreditAssessmentDbContext(fixture.Options<CreditAssessmentDbContext>("credit")))
        {
            context.Applications.Add(item);
            await context.SaveChangesAsync();
        }

        var assessor = await TokenAsync();
        var reviewer = await TokenAsync();
        var reader = await TokenAsync();
        var intake = (await fixture.TokensAsync("banking-operator")).GetProperty("access_token").GetString()!;
        var intakeId = new JsonWebToken(intake).Subject;
        var assessorId = new JsonWebToken(assessor).Subject;
        var reviewerId = new JsonWebToken(reviewer).Subject;
        var readerId = new JsonWebToken(reader).Subject;
        var settings = new Dictionary<string, string?>
        {
            ["Credit:FinancialCalculation:Version"] = "synthetic-v1",
            ["Credit:FinancialCalculation:IncludeHousing"] = "true",
            [$"BankingResources:Subjects:{assessorId}:Write:CreditApplications:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{reviewerId}:Write:CreditApplications:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{readerId}:Read:CreditApplications:0"] = item.Id.ToString(),
            [$"BankingResources:Subjects:{intakeId}:Write:CreditApplications:0"] = item.Id.ToString()
        };
        await using var app = await fixture.BankingAppAsync("CreditAssessment", resourceSettings: settings);
        using var client = app.GetTestClient();
        var path = $"/credit-applications/{item.Id}";
        var version = item.Version;
        Use(reader);
        var begin = new { officer = assessorId, reason = "Initial review", expectedVersion = version };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path + "/assessment-start", begin)).StatusCode);

        Use(assessor);
        await Post("document-requests", new { reason = "Updated income evidence", expectedVersion = version });
        const string updatedEvidence = "protected:updated-salary";
        var attachment = new { type = "income", protectedReference = updatedEvidence, expectedVersion = version };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/documents", attachment)).StatusCode);
        Use(intake);
        await Post("documents", attachment);
        await Post("resubmission", new { expectedVersion = version });

        Use(assessor);
        begin = new { officer = assessorId, reason = "Initial review", expectedVersion = version };
        await Post("assessment-start", begin);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(path + "/assessment-start", begin)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        await Post("assessments", new { factors = new[] { new { code = "income", rationale = "Verified", evidenceReference = evidence } }, expectedVersion = version });
        await Post("recommendations", new { recommendation = "Approve", rationale = "Verified", evidenceReference = evidence, expectedVersion = version });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/reviews",
            new { reviewer = assessorId, reason = "Self-review", expectedVersion = version })).StatusCode);
        await Post("reviews", new { reviewer = reviewerId, reason = "Independent review", expectedVersion = version });
        var decision = new { approved = true, rationale = "Evidence reviewed", evidenceReference = evidence, expectedVersion = version };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/decisions", decision)).StatusCode);
        Use(reviewer);
        await Post("decisions", decision);

        Use(reader);
        var details = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Approved", details.GetProperty("status").GetString());
        var assessment = Assert.Single(details.GetProperty("assessments").EnumerateArray());
        Assert.Equal(1800, assessment.GetProperty("disposableMonthlyIncome").GetDecimal());
        var document = Assert.Single(details.GetProperty("documents").EnumerateArray(),
            entry => entry.GetProperty("protectedReference").GetString() == updatedEvidence);
        Assert.Equal(intakeId, document.GetProperty("actor").GetString());
        var assignment = Assert.Single(details.GetProperty("statusHistory").EnumerateArray(),
            entry => entry.GetProperty("newStatus").GetString() == "Assessing");
        Assert.Equal(assessorId, assignment.GetProperty("assignedOfficer").GetString());
        var final = Assert.Single(details.GetProperty("decisionHistory").EnumerateArray(),
            entry => entry.GetProperty("status").GetString() == "Approved");
        Assert.Equal(reviewerId, final.GetProperty("actor").GetString());
        Assert.Equal("Evidence reviewed", final.GetProperty("rationale").GetString());
        var review = Assert.Single(details.GetProperty("reviewRequests").EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, review.GetProperty("completedAtUtc").ValueKind);

        async Task<string> TokenAsync() => (await fixture.TokensAsync("credit-officer")).GetProperty("access_token").GetString()!;
        void Use(string token) => client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        async Task Post(string action, object body)
        {
            using var response = await client.PostAsJsonAsync(path + "/" + action, body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            version = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt64();
        }
    }
}
