using System.Net;
using System.Net.Http.Json;
using BankSphere.AI.Contracts;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task CopilotRequiresExactReadGrantsAndSyntheticEvidence(bool transactionGrant, bool operational, bool expectedEvidence)
    {
        var evidence = new FraudEvidenceFixture(operational ? "operational" : "amount");
        var provider = new FakeChatClient();
        using var root = CreateApp(provider, services: services => AddFraudFixture(services, evidence, new TrackingFraudStore()),
            caseId: evidence.CaseId);
        using var app = root.WithWebHostBuilder(host =>
        {
            host.UseSetting("BankingResources:Subjects:test-investigator:Write:Transactions:0", evidence.TransactionId.ToString("D"));
            if (transactionGrant)
                host.UseSetting("BankingResources:Subjects:test-investigator:Read:Transactions:0", evidence.TransactionId.ToString("D"));
        });
        using var client = Investigator(app);
        const string url = "/api/ai/copilot/stream";
        using var forbidden = await client.PostAsJsonAsync(url,
            new CopilotRequest(CopilotEntityType.Transaction, Guid.NewGuid(), "What evidence is required?"));
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        Assert.Equal(0, evidence.TransactionReads);
        if (!transactionGrant)
        {
            using var writeOnly = await client.PostAsJsonAsync(url,
                new CopilotRequest(CopilotEntityType.Transaction, evidence.TransactionId, "What evidence is required?"));
            Assert.Equal(HttpStatusCode.NotFound, writeOnly.StatusCode);
        }

        using var response = await client.PostAsJsonAsync(url,
            new CopilotRequest(CopilotEntityType.FraudInvestigation, evidence.CaseId, "What evidence is required?"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("event: status", body, StringComparison.Ordinal);
        Assert.Equal(expectedEvidence, body.Contains("event: evidence", StringComparison.Ordinal));
        Assert.Contains("event: done", body, StringComparison.Ordinal);
        Assert.Equal(transactionGrant ? 1 : 0, evidence.TransactionReads);
        Assert.Equal(0, provider.Calls);
    }
}
