using System.Net;
using System.Net.Http.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Fact]
    public async Task SqlCheckpointResumesExpiredLeaseAndCommitsApprovalExactlyOnceAcrossHosts()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        var execution = Guid.NewGuid();
        using (var host = fixture.Host())
        {
            var checkpoints = host.Services.GetRequiredService<IWorkflowStateRepository>();
            var now = fixture.Clock.GetUtcNow();
            var running = new WorkflowCheckpoint(new(execution, fixture.Reads.CaseId, WorkflowState.Running, 1,
                null, null, now, "agent_review"), 1, now.AddSeconds(-1), null, null);
            Assert.True(await checkpoints.TrySaveAsync(running, null, default));
        }

        WorkflowStatus paused;
        using (var restarted = fixture.Host())
        using (var client = SqlStateFixture.Investigator(restarted))
        {
            using var requester = SqlStateFixture.Investigator(restarted, "requester");
            using var response = await requester.PostAsync(fixture.Workflow + "/start", null);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            paused = (await response.Content.ReadFromJsonAsync<WorkflowStatus>())!;
            Assert.Equal(execution, paused.ExecutionId);
            Assert.Equal(WorkflowState.AwaitingApproval, paused.State);
            Assert.Equal("human_approval", paused.CurrentStep);
            var pending = await client.GetFromJsonAsync<ApprovalRequestView[]>("/api/approvals/pending");
            Assert.Equal(execution, Assert.Single(pending!).Id);
            var dashboard = await client.GetFromJsonAsync<DashboardSection>("/operations/dashboard/ai");
            Assert.Equal(1, Assert.Single(dashboard!.Snapshot["pendingApprovals"]).Value);
            Assert.Equal(new DashboardValue("AwaitingApproval", 1), Assert.Single(dashboard.Snapshot["workflowsByState"]));
            using var ungrantedHost = fixture.Host(grant: false);
            using var ungranted = SqlStateFixture.Investigator(ungrantedHost);
            var empty = await ungranted.GetFromJsonAsync<DashboardSection>("/operations/dashboard/ai");
            Assert.Equal(0, Assert.Single(empty!.Snapshot["pendingApprovals"]).Value);
            Assert.Empty(empty.Snapshot["workflowsByState"]);
        }

        using var firstHost = fixture.Host();
        using var secondHost = fixture.Host();
        using var first = SqlStateFixture.Investigator(firstHost);
        using var second = SqlStateFixture.Investigator(secondHost);
        var path = $"/api/approvals/{execution:D}";
        var request = new ApprovalDecisionRequest(paused.Revision);
        var calls = new[] { first.PostAsJsonAsync(path + "/approve", request), second.PostAsJsonAsync(path + "/reject", request) };
        var decisions = await Task.WhenAll(calls);
        Assert.Contains(decisions, item => item.StatusCode == HttpStatusCode.Conflict);
        var winner = Assert.Single(decisions, item => item.StatusCode == HttpStatusCode.OK);
        var completed = (await winner.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        Assert.Equal(paused.Revision + 1, completed.Revision);
        var winningRoute = completed.State == WorkflowState.Completed ? "/approve" : "/reject";
        using var replay = await second.PostAsJsonAsync(path + winningRoute, request);
        Assert.Equal(completed, await replay.Content.ReadFromJsonAsync<WorkflowStatus>());
        foreach (var response in decisions)
            response.Dispose();
        var audit = await first.GetFromJsonAsync<ApprovalRequestView>(path);
        Assert.Equal("test-investigator", audit!.DecidedBy);
        Assert.NotNull(audit.DecidedAtUtc);
        Assert.True(Guid.TryParse(audit.DecisionCorrelationId, out _));
        var auditPath = $"/operations/audit/ai-approvals?entity={execution:D}&actor=test-investigator&correlation={audit.DecisionCorrelationId}";
        var records = await first.GetFromJsonAsync<ApprovalAuditPage>(auditPath);
        var entry = Assert.Single(records!.Items);
        Assert.Equal(fixture.Reads.CaseId, entry.CaseId);
        Assert.Equal("Pending", entry.PreviousState);
        Assert.Equal(audit.Status.ToString(), entry.ResultingState);
        Assert.Equal("succeeded", entry.Outcome);
        using var unscopedHost = fixture.Host(grant: false);
        using var unscoped = SqlStateFixture.Investigator(unscopedHost);
        Assert.Empty((await unscoped.GetFromJsonAsync<ApprovalAuditPage>(auditPath))!.Items);
        Assert.Equal(5, fixture.Provider.Calls);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("missing")]
    [InlineData("unauthorized")]
    [InlineData("service")]
    [InlineData("separation")]
    [InlineData("evidence")]
    [InlineData("approved")]
    public async Task SqlApprovalRejectsUnsafeTransitionsAndSupportsEvidenceRequest(string scenario)
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host();
        using var client = SqlStateFixture.Investigator(host, scenario == "separation" ? "investigator" : "requester");
        using var started = await client.PostAsync(fixture.Workflow + "/start", null);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var state = (await started.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        var url = $"/api/approvals/{state.ExecutionId:D}";
        using var otherHost = fixture.Host(grant: scenario != "unauthorized");
        using var reviewer = SqlStateFixture.Investigator(otherHost, scenario == "service" ? "agent-delegation" : "investigator");
        if (scenario == "expired")
            fixture.Clock.Now = fixture.Clock.Now.AddDays(3);
        if (scenario == "missing")
        {
            await using var connection = new SqlConnection(fixture.Connection);
            await connection.OpenAsync();
            await using var remove = new SqlCommand("DELETE FROM dbo.ai_workflows WHERE case_id=@case", connection);
            remove.Parameters.AddWithValue("case", fixture.Reads.CaseId);
            Assert.Equal(1, await remove.ExecuteNonQueryAsync());
        }
        using var response = await reviewer.PostAsJsonAsync(url + (scenario == "evidence" ? "/request-evidence" : "/approve"),
            new ApprovalDecisionRequest(state.Revision));
        Assert.Equal(scenario switch { "expired" => HttpStatusCode.Gone, "service" or "separation" => HttpStatusCode.Forbidden, "evidence" or "approved" => HttpStatusCode.OK, _ => HttpStatusCode.NotFound },
            response.StatusCode);
        if (scenario == "evidence")
        {
            var updated = (await response.Content.ReadFromJsonAsync<WorkflowStatus>())!;
            Assert.Equal(WorkflowState.NeedsMoreEvidence, updated.State);
        }
        if (scenario == "approved")
        {
            Assert.Equal(WorkflowState.Completed, (await response.Content.ReadFromJsonAsync<WorkflowStatus>())!.State);
            Assert.Equal(5, fixture.Provider.Calls);
        }
    }

    [Fact]
    public async Task SqlSessionChatStoresOnlyRedactedTurnsAndRequiresTheCurrentRevision()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host(provider: new FakeChatClient());
        using var client = SqlStateFixture.Investigator(host);
        using var created = await client.PostAsync("/api/ai/sessions", null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var session = (await created.Content.ReadFromJsonAsync<AgentSession>())!;
        var path = $"/api/ai/sessions/{session.Id:D}";
        var request = new SessionChatRequest("I need help at fictitious@example.test", session.Revision);
        using var response = await client.PostAsJsonAsync(path + "/chat", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var replay = await client.PostAsJsonAsync(path + "/chat", request);
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        var saved = (await client.GetFromJsonAsync<AgentSession>(path))!;
        Assert.Equal(new AgentSessionMessage("user", "I need help at [redacted]"), saved.Messages[0]);
        Assert.Equal("assistant", saved.Messages[1].Role);
        Assert.Equal(session.Revision + 1, saved.Revision);
    }

    [Fact]
    public async Task SqlSessionRetainsOnlyBoundedOwnerScopedEncryptedHistoryAndExpires()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host();
        var repo = host.Services.GetRequiredService<IAgentSessionRepository>();
        var now = fixture.Clock.GetUtcNow();
        var session = new AgentSession(Guid.NewGuid(), "alice", 1, now, now.AddMinutes(5), [new("user", "sentinel conversation")]);
        await repo.CreateAsync(session, default);
        Assert.Null(await repo.GetAsync(session.Id, "ALICE", default));
        Assert.False(await repo.TryUpdateAsync(session with { Revision = 3 }, 2, default));
        using var restarted = fixture.Host();
        var recovered = restarted.Services.GetRequiredService<IAgentSessionRepository>();
        Assert.Equal("sentinel conversation", Assert.Single((await recovered.GetAsync(session.Id, "alice", default))!.Messages).Text);
        await using var connection = new SqlConnection(fixture.Connection);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT messages FROM dbo.ai_sessions WHERE id=@id", connection);
        command.Parameters.AddWithValue("id", session.Id);
        var ciphertext = Assert.IsType<byte[]>(await command.ExecuteScalarAsync());
        Assert.DoesNotContain("sentinel conversation", System.Text.Encoding.UTF8.GetString(ciphertext), StringComparison.Ordinal);
        fixture.Clock.Now = now.AddHours(1);
        Assert.Null(await recovered.GetAsync(session.Id, "alice", default));
        Assert.Equal(1, await recovered.PurgeExpiredAsync(fixture.Clock.Now, default));
    }

    private sealed class SqlStateClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SqlStateFixture(string serverConnection, string database) : IAsyncDisposable
    {
        public WorkflowReads Reads { get; } = new("normal");
        public FakeChatClient Provider { get; } = new() { WorkflowMode = true };
        public SqlStateClock Clock { get; } = new();
        public string Connection { get; } = new SqlConnectionStringBuilder(serverConnection) { InitialCatalog = database }.ConnectionString;
        public string Workflow => $"/api/investigations/{Reads.CaseId:D}";

        public static async Task<SqlStateFixture> CreateAsync()
        {
            var database = $"BankSphereAI_StateTest_{Guid.NewGuid():N}";
            var server = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BANKSPHERE_TEST_SQL_CONNECTION")
                ?? @"Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true") { InitialCatalog = "master" };
            await using var connection = new SqlConnection(server.ConnectionString);
            await connection.OpenAsync();
            await using var create = new SqlCommand($"CREATE DATABASE [{database}]", connection);
            await create.ExecuteNonQueryAsync();
            return new SqlStateFixture(server.ConnectionString, database);
        }

        public WebApplicationFactory<Program> Host(bool grant = true, FakeChatClient? provider = null) => CreateApp(provider ?? Provider, services: services =>
        {
            services.RemoveAll<IFraudReadGateway>();
            services.AddSingleton<IFraudReadGateway>(Reads);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        }, caseId: Reads.CaseId).WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Development");
            host.UseSetting("ConnectionStrings:ai-state", Connection);
            if (grant)
                host.UseSetting("BankingState:CasesByInvestigator:test-investigator:0", Reads.CaseId.ToString("D"));
        });

        public static HttpClient Investigator(WebApplicationFactory<Program> host, string role = "investigator")
        {
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Add("X-Test-User", role);
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            if (!database.StartsWith("BankSphereAI_StateTest_", StringComparison.Ordinal))
                throw new InvalidOperationException("Invalid SQL test database name.");
            using var pool = new SqlConnection(Connection);
            SqlConnection.ClearPool(pool);
            await using var connection = new SqlConnection(serverConnection);
            await connection.OpenAsync();
            await using var drop = new SqlCommand($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
