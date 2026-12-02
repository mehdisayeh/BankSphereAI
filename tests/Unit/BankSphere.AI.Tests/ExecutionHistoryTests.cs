using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.AI.Contracts;
using BankSphere.SharedKernel;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Fact]
    public async Task SqlConversationDirectoryAndMutationsEnforceOwnerRetentionAndRevision()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host();
        using var reader = SqlStateFixture.Investigator(host);
        using var other = SqlStateFixture.Investigator(host, "requester");
        var first = await CreateAsync(reader);
        var second = await CreateAsync(reader);
        var foreign = await CreateAsync(other);
        var path = $"/api/ai/sessions/{first.Id:D}";

        using var deniedHistory = await other.GetAsync(path);
        using var deniedRename = await other.PatchAsJsonAsync(path, new RenameConversationRequest("Foreign", first.Revision));
        using var deniedDelete = await other.DeleteAsync(path + "?revision=1");
        Assert.All(new[] { deniedHistory, deniedRename, deniedDelete }, item => Assert.Equal(HttpStatusCode.NotFound, item.StatusCode));
        var page = (await reader.GetFromJsonAsync<ConversationPage>("/api/ai/sessions?limit=1"))!;
        Assert.Equal(1, page.NextOffset);
        var next = (await reader.GetFromJsonAsync<ConversationPage>("/api/ai/sessions?offset=1&limit=1"))!;
        Assert.Null(next.NextOffset);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), new[] { page.Items[0].Id, next.Items[0].Id }.Order());
        Assert.Contains(foreign.Id, (await other.GetFromJsonAsync<ConversationPage>("/api/ai/sessions"))!.Items.Select(item => item.Id));

        var changes = await Task.WhenAll(
            reader.PatchAsJsonAsync(path, new RenameConversationRequest("Mortgage Help", 1)),
            reader.PatchAsJsonAsync(path, new RenameConversationRequest("Mortgage Support", 1)));
        var renamed = Assert.Single(changes, result => result.StatusCode == HttpStatusCode.OK);
        Assert.Single(changes, result => result.StatusCode == HttpStatusCode.Conflict);
        var view = (await renamed.Content.ReadFromJsonAsync<ConversationSummary>())!;
        foreach (var response in changes)
            response.Dispose();
        Assert.Equal(2, view.Revision);
        Assert.Equal(first.CreatedAtUtc, view.LastActivityAtUtc);
        Assert.Equal(view, Assert.Single((await reader.GetFromJsonAsync<ConversationPage>("/api/ai/sessions?search=mortgage"))!.Items));
        using var stale = await reader.DeleteAsync(path + "?revision=1");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var deleted = await reader.DeleteAsync(path + "?revision=2");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await reader.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        fixture.Clock.Now = fixture.Clock.Now.AddDays(2);
        Assert.Empty((await reader.GetFromJsonAsync<ConversationPage>("/api/ai/sessions"))!.Items);

        static async Task<AgentSession> CreateAsync(HttpClient client)
        {
            using var created = await client.PostAsync("/api/ai/sessions", null);
            created.EnsureSuccessStatusCode();
            return (await created.Content.ReadFromJsonAsync<AgentSession>())!;
        }
    }

    [Fact]
    public async Task SqlWorkflowHistoryRetainsPreviousExecutionsAcrossHostsAndEnforcesCaseScope()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host();
        using var requester = SqlStateFixture.Investigator(host, "requester");
        using var reviewer = SqlStateFixture.Investigator(host);
        using var started = await requester.PostAsync(fixture.Workflow + "/start", null);
        var first = (await started.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        using var approved = await reviewer.PostAsJsonAsync($"/api/approvals/{first.ExecutionId:D}/approve", new ApprovalDecisionRequest(first.Revision));
        approved.EnsureSuccessStatusCode();
        fixture.Clock.Now = fixture.Clock.Now.AddMinutes(1);
        fixture.Reads.CaseVersion++;
        using var restarted = fixture.Host();
        using var other = SqlStateFixture.Investigator(restarted);
        using var secondStart = await requester.PostAsync(fixture.Workflow + "/start", null);
        var second = (await secondStart.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        Assert.NotEqual(first.ExecutionId, second.ExecutionId);
        fixture.Clock.Now = fixture.Clock.Now.AddMinutes(1);
        var list = (await other.GetFromJsonAsync<WorkflowExecutionPage>(fixture.Workflow + "/executions?limit=1"))!;
        Assert.Equal(second.ExecutionId, Assert.Single(list.Items).Status.ExecutionId);
        Assert.Equal(1, list.NextOffset);
        var filtered = (await other.GetFromJsonAsync<WorkflowExecutionPage>("/api/ai/workflow-executions?state=Completed"))!;
        Assert.Equal(first.ExecutionId, Assert.Single(filtered.Items).Status.ExecutionId);
        var from = Uri.EscapeDataString((first.UpdatedAtUtc + TimeSpan.FromSeconds(30)).ToString("O", CultureInfo.InvariantCulture));
        var window = (await other.GetFromJsonAsync<WorkflowExecutionPage>($"/api/ai/workflow-executions?fromUtc={from}"))!;
        Assert.Equal(second.ExecutionId, Assert.Single(window.Items).Status.ExecutionId);
        var path = fixture.Workflow + $"/executions/{first.ExecutionId:D}";
        var old = (await other.GetFromJsonAsync<WorkflowExecutionDetails>(path))!;
        Assert.Equal(WorkflowState.Completed, old.Execution.Status.State);
        Assert.Equal(5, old.Stages.Count);
        Assert.Equal(HumanApprovalStatus.Approved, Assert.Single(old.Approvals).Status);
        Assert.Equal(first.ExecutionId, old.Report!.ExecutionId);
        Assert.All(old.Stages, stage => Assert.Empty(stage.EvidenceIds));
        using var wrongCase = await other.GetAsync($"/api/investigations/{Guid.NewGuid():D}/executions/{first.ExecutionId:D}");
        Assert.Equal(HttpStatusCode.NotFound, wrongCase.StatusCode);
        using var deniedStream = await other.GetAsync($"/api/investigations/{Guid.NewGuid():D}/executions/{first.ExecutionId:D}/events");
        Assert.Equal(HttpStatusCode.NotFound, deniedStream.StatusCode);
        var dashboard = (await other.GetFromJsonAsync<DashboardSection>("/operations/dashboard/ai"))!;
        Assert.Equal(2, dashboard.Period["executionStarts"].Sum(point => point.Value));
        Assert.Equal(new DashboardValue("AwaitingApproval", 1), Assert.Single(dashboard.Snapshot["workflowsByState"]));
    }

    [Theory]
    [InlineData(false, "workflow.completed")]
    [InlineData(true, "workflow.cancelled")]
    public async Task SqlWorkflowProgressFlushesWhileAgentsRunAndReplaysTerminalEvent(bool cancel, string terminal)
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        var provider = new FakeChatClient { WorkflowMode = true, Block = true };
        using var host = fixture.Host(provider: provider);
        using var requester = SqlStateFixture.Investigator(host, "requester");
        using var reviewer = SqlStateFixture.Investigator(host);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var stopWork = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var start = requester.PostAsync(fixture.Workflow + "/start", null, stopWork.Token);
        await provider.Started.Task.WaitAsync(timeout.Token);
        var listed = (await reviewer.GetFromJsonAsync<WorkflowExecutionPage>(fixture.Workflow + "/executions", timeout.Token))!;
        var run = Assert.Single(listed.Items);
        var url = fixture.Workflow + $"/executions/{run.Status.ExecutionId:D}";
        WorkflowProgressEvent first;
        using (var stream = await reviewer.GetAsync(url + "/events", HttpCompletionOption.ResponseHeadersRead, timeout.Token))
        {
            Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
            using var body = new StreamReader(await stream.Content.ReadAsStreamAsync(timeout.Token));
            first = (await ReadEventAsync(body, timeout.Token))!;
            Assert.Equal("workflow.started", first.Type);
            Assert.Equal(run.CorrelationId, first.CorrelationId);
            Assert.False(start.IsCompleted);
        }
        Assert.False(provider.CancellationObserved.Task.IsCompleted);

        if (cancel)
        {
            await stopWork.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
            await provider.CancellationObserved.Task.WaitAsync(timeout.Token);
        }
        else
        {
            provider.Release.TrySetResult();
            using var paused = await start;
            var state = (await paused.Content.ReadFromJsonAsync<WorkflowStatus>(timeout.Token))!;
            using var approved = await reviewer.PostAsJsonAsync($"/api/approvals/{state.ExecutionId:D}/approve",
                new ApprovalDecisionRequest(state.Revision), timeout.Token);
            approved.EnsureSuccessStatusCode();
        }

        using var restarted = fixture.Host();
        using var resumed = SqlStateFixture.Investigator(restarted);
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "/events");
        request.Headers.Add("Last-Event-ID", first.Sequence.ToString(CultureInfo.InvariantCulture));
        using var replay = await resumed.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        using var recovered = new StreamReader(await replay.Content.ReadAsStreamAsync(timeout.Token));
        var events = new List<WorkflowProgressEvent>();
        while (await ReadEventAsync(recovered, timeout.Token) is { } item)
            events.Add(item);
        Assert.Equal(events.Select(item => item.Sequence).Distinct().Order(), events.Select(item => item.Sequence));
        Assert.All(events, item => Assert.True(item.Sequence > first.Sequence));
        Assert.Contains(events, item => item.Type == "tool.started");
        Assert.Contains(events, item => item.Type == "tool.completed");
        Assert.Contains(events, item => item.Type == "evidence.collected");
        Assert.Equal(terminal, Assert.Single(events, item => item.Terminal).Type);
        if (!cancel)
        {
            Assert.Contains(events, item => item.Type == "approval.required" && !item.Terminal);
            Assert.Equal(6, events.Count(item => item.Type == "stage.completed"));
        }
    }

    [Fact]
    public async Task SqlWorkflowProgressReplaysFailureWithoutInventingACompletedStage()
    {
        await using var fixture = await SqlStateFixture.CreateAsync();
        using var host = fixture.Host(provider: new FakeChatClient { WorkflowMode = true, Hallucinate = true });
        using var reviewer = SqlStateFixture.Investigator(host);
        using var started = await reviewer.PostAsync(fixture.Workflow + "/start", null);
        var failed = (await started.Content.ReadFromJsonAsync<WorkflowStatus>())!;
        Assert.Equal(WorkflowState.Failed, failed.State);
        var url = fixture.Workflow + $"/executions/{failed.ExecutionId:D}/events";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await reviewer.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        using var body = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        var events = new List<WorkflowProgressEvent>();
        while (await ReadEventAsync(body, timeout.Token) is { } item)
            events.Add(item);
        Assert.Contains(events, item => item.Type == "stage.started" && item.Stage == "Transaction");
        Assert.DoesNotContain(events, item => item.Type == "stage.completed" && item.Stage == "Transaction");
        Assert.Equal("workflow.failed", Assert.Single(events, item => item.Terminal).Type);
    }

    private static async Task<WorkflowProgressEvent?> ReadEventAsync(StreamReader stream, CancellationToken token)
    {
        while (await stream.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
                return JsonSerializer.Deserialize<WorkflowProgressEvent>(line[6..], JsonSerializerOptions.Web);
        }
        return null;
    }
}
