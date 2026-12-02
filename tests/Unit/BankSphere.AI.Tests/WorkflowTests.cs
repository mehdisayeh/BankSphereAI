using System.Net;
using System.Net.Http.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Orchestration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Fact]
    public async Task SequentialWorkflowPausesAndResumesFromDiskWithoutReplayingAgents()
    {
        using var fixture = new WorkflowFixture("parallel");
        using var first = fixture.CreateClient("requester");
        var pending = await fixture.StartAsync(first);
        Assert.Equal(WorkflowState.AwaitingApproval, pending.State);
        Assert.Equal(InvestigationRoute.Normal, pending.Route);
        Assert.Equal([InvestigationStage.Transaction, InvestigationStage.Compliance, InvestigationStage.Evidence,
            InvestigationStage.Supervisor, InvestigationStage.Report], fixture.Provider.WorkflowStages);
        Assert.Equal(pending, await fixture.StartAsync(first));
        var draft = await first.GetFromJsonAsync<WorkflowReport>(fixture.Path + "/report");
        Assert.Equal(WorkflowState.AwaitingApproval, draft!.State);
        Assert.Contains(fixture.Reads.TransactionId, draft.Report.Stages[^1].EvidenceIds);

        using var afterRestart = fixture.CreateClient();
        var approval = new WorkflowApprovalRequest(pending.ExecutionId, pending.Revision, true);
        using var approved = await afterRestart.PostAsJsonAsync(fixture.Path + "/decision", approval);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var completed = await approved.Content.ReadFromJsonAsync<WorkflowStatus>();
        Assert.Equal(WorkflowState.Completed, completed!.State);
        using var replay = await afterRestart.PostAsJsonAsync(fixture.Path + "/decision", approval);
        Assert.Equal(completed, await replay.Content.ReadFromJsonAsync<WorkflowStatus>());
        using var conflict = await afterRestart.PostAsJsonAsync(fixture.Path + "/decision", approval with { Approve = false });
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(completed, await afterRestart.GetFromJsonAsync<WorkflowStatus>(fixture.Path + "/status"));
        Assert.Equal(5, fixture.Provider.Calls);
    }

    [Theory]
    [InlineData("missing", InvestigationRoute.MissingEvidence)]
    [InlineData("branch failure", InvestigationRoute.MissingEvidence)]
    [InlineData("elevated", InvestigationRoute.EnhancedCompliance)]
    [InlineData("amount", InvestigationRoute.ManualEscalation)]
    public async Task WorkflowRoutesFromAuthorizedEvidence(string scenario, InvestigationRoute expectedRoute)
    {
        using var fixture = new WorkflowFixture(scenario);
        using var client = fixture.CreateClient("requester");
        var pending = await fixture.StartAsync(client);
        Assert.Equal(WorkflowState.AwaitingApproval, pending.State);
        Assert.Equal(expectedRoute, pending.Route);
        var report = (await client.GetFromJsonAsync<WorkflowReport>(fixture.Path + "/report"))!.Report;
        if (scenario == "branch failure")
        {
            Assert.Equal(EvidenceBranch.TransactionHistory, Assert.Single(report.UnavailableSources));
            Assert.Equal(InvestigationConclusion.Clear, report.Stages.Single(stage => stage.Stage == InvestigationStage.Compliance).Conclusion);
        }
        var decision = new WorkflowApprovalRequest(pending.ExecutionId, pending.Revision, false);
        if (scenario == "elevated")
        {
            using var denied = await client.PostAsJsonAsync(fixture.Path + "/decision", decision);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var compliance = fixture.CreateClient("compliance-investigator");
            using var rejected = await compliance.PostAsJsonAsync(fixture.Path + "/decision", decision);
            Assert.Equal(WorkflowState.Rejected, (await rejected.Content.ReadFromJsonAsync<WorkflowStatus>())!.State);
        }
    }

    [Fact]
    public async Task DeniedParallelEvidenceNeverReachesAnAgent()
    {
        using var fixture = new WorkflowFixture("branch forbidden");
        using var client = fixture.CreateClient();
        using var denied = await client.PostAsync(fixture.Path + "/start", null);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(0, fixture.Provider.Calls);
        using var report = await client.GetAsync(fixture.Path + "/report");
        Assert.Equal(HttpStatusCode.NotFound, report.StatusCode);
    }

    [Fact]
    public async Task WorkflowDeadlinePersistsSafeFailure()
    {
        using var fixture = new WorkflowFixture("normal", block: true, timeout: TimeSpan.FromSeconds(3));
        using var client = fixture.CreateClient();
        var request = fixture.StartAsync(client);
        await fixture.Provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var result = await request;
        Assert.Equal(WorkflowState.Failed, result.State);
        Assert.Equal("workflow.timeout", result.Failure);
        await fixture.Provider.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CallerCancellationStopsWorkAndDuplicateTriggerReturnsTheRunningId()
    {
        using var fixture = new WorkflowFixture("normal", block: true);
        using var client = fixture.CreateClient();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request = client.PostAsync(fixture.Path + "/start", null, cancellation.Token);
        await fixture.Provider.Started.Task.WaitAsync(cancellation.Token);
        var duplicate = await fixture.StartAsync(client);
        Assert.Equal(WorkflowState.Running, duplicate.State);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        WorkflowStatus? observed;
        do
        {
            observed = await client.GetFromJsonAsync<WorkflowStatus>(fixture.Path + "/status", deadline.Token);
            if (observed?.State == WorkflowState.Running)
                await Task.Delay(20, deadline.Token);
        } while (observed?.State == WorkflowState.Running);
        Assert.Equal(WorkflowState.Cancelled, observed!.State);
        Assert.Equal(duplicate.ExecutionId, observed.ExecutionId);
        await fixture.Provider.CancellationObserved.Task.WaitAsync(deadline.Token);
        Assert.Equal(1, fixture.Provider.Calls);
    }

    [Fact]
    public async Task UnverifiedModelCitationsNeverProduceAnApprovableReport()
    {
        using var fixture = new WorkflowFixture("normal", hallucinate: true);
        using var client = fixture.CreateClient();
        var failed = await fixture.StartAsync(client);
        Assert.Equal(WorkflowState.Failed, failed.State);
        Assert.Equal("workflow.invalid_agent_output", failed.Failure);
        using var invalid = await client.PostAsJsonAsync(fixture.Path + "/decision",
            new WorkflowApprovalRequest(failed.ExecutionId, failed.Revision, true));
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
    }

    private sealed class WorkflowFixture : IDisposable
    {
        private readonly string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"BankSphereWorkflow-{Guid.NewGuid():N}");
        private readonly WebApplicationFactory<Program> factory;
        public WorkflowReads Reads { get; }
        public FakeChatClient Provider { get; }
        public string Path => $"/api/investigations/{Reads.CaseId:D}";

        public WorkflowFixture(string scenario, bool block = false, TimeSpan? timeout = null, bool hallucinate = false)
        {
            Reads = new WorkflowReads(scenario);
            Provider = new FakeChatClient { WorkflowMode = true, Block = block, Hallucinate = hallucinate };
            factory = CreateApp(Provider, services: services =>
            {
                services.RemoveAll<IFraudReadGateway>();
                services.AddSingleton<IFraudReadGateway>(Reads);
                services.AddSingleton(new InvestigationWorkflowLimits(timeout ?? TimeSpan.FromSeconds(15)));
            }, caseId: Reads.CaseId);
        }

        public HttpClient CreateClient(string role = "investigator")
        {
            var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["BankingAi:WorkflowCheckpointDirectory"] = directory })));
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Add("X-Test-User", role);
            return client;
        }

        public async Task<WorkflowStatus> StartAsync(HttpClient client)
        {
            using var response = await client.PostAsync(Path + "/start", null);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        }

        public void Dispose()
        {
            factory.Dispose();
            File.Delete(System.IO.Path.Combine(directory, $"{Reads.CaseId:N}.json"));
            if (Directory.Exists(directory))
                Directory.Delete(directory);
        }
    }

    private sealed class WorkflowReads(string scenario) : IFraudReadGateway
    {
        private readonly Guid customer = Guid.NewGuid();
        private readonly Guid account = Guid.NewGuid();
        private static readonly DateTimeOffset Date = new(2025, 5, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly TaskCompletionSource historyEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource riskEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Guid CaseId { get; } = Guid.NewGuid();
        public Guid TransactionId { get; } = Guid.NewGuid();
        public long CaseVersion { get; set; } = 1;

        public Task<FraudCaseEvidence> GetFraudCaseEvidenceAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new FraudCaseEvidence(CaseId, TransactionId, customer, account, CaseVersion, [], []));

        public Task<FraudTransaction> GetTransactionDetailsAsync(Guid id, CancellationToken token) =>
            Task.FromResult(new FraudTransaction(TransactionId, customer, account, scenario == "amount" ? 12000 : 100, "EUR", Date, true));

        public async Task<FraudHistory> GetCustomerTransactionHistoryAsync(Guid id, CancellationToken token)
        {
            if (scenario == "branch failure")
                throw new FraudAnalysisException(FraudAnalysisFailure.SourceUnavailable);
            if (scenario == "branch forbidden")
                throw new FraudAnalysisException(FraudAnalysisFailure.Forbidden);
            historyEntered.TrySetResult();
            if (scenario == "parallel")
                await riskEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            var items = scenario == "missing" ? [] : Enumerable.Range(1, 3)
                .Select(index => new FraudHistoryItem(Guid.NewGuid(), 100, Date.AddDays(-index))).ToArray();
            return new FraudHistory(TransactionId, customer, items, false, false, null);
        }

        public async Task<FraudCustomerRisk> GetCustomerRiskProfileAsync(Guid id, CancellationToken token)
        {
            riskEntered.TrySetResult();
            if (scenario == "parallel")
                await historyEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            return new FraudCustomerRisk(customer, scenario == "elevated" ? "Pending" : "Verified", null, null, null);
        }
    }
}
