using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public interface IWorkflowStateRepository : IWorkflowCheckpointRepository;

public interface IApprovalRepository
{
    Task<ApprovalRequestView?> FindAsync(Guid id, CancellationToken token);
    Task<IReadOnlyList<ApprovalRequestView>> ListPendingAsync(Guid[] caseIds, bool compliance, Guid? before, int limit, CancellationToken token);
    Task<WorkflowStatus> DecideAsync(ApprovalRequestView approval, long caseVersion, ApprovalDecision decision,
        string actor, string correlationId, CancellationToken token);
}

public sealed record WorkflowStateCount(string State, long Count);
public sealed record WorkflowDashboard(IReadOnlyList<WorkflowStateCount> Workflows, long PendingApprovals, IReadOnlyDictionary<int, long> DailyStarts);

public interface IWorkflowDashboardRepository
{
    Task<WorkflowDashboard> ReadDashboardAsync(Guid[] caseIds, bool compliance, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken token);
}

public interface IAgentSessionRepository
{
    Task CreateAsync(AgentSession session, CancellationToken token);
    Task<AgentSession?> GetAsync(Guid id, string owner, CancellationToken token);
    Task<bool> TryUpdateAsync(AgentSession session, long expectedRevision, CancellationToken token);
    Task<ConversationPage> ListAsync(string owner, string search, int offset, int limit, CancellationToken token);
    Task<bool> TryDeleteAsync(Guid id, string owner, long revision, CancellationToken token);
    Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken token);
}

public interface IWorkflowExecutionContextCache
{
    Task UpdateAsync(WorkflowStatus status, CancellationToken token);
}

public sealed class WorkflowCheckpointService(IWorkflowCheckpointRepository repository, IWorkflowExecutionContextCache? cache = null)
{
    public Task<WorkflowCheckpoint?> GetAsync(Guid caseId, CancellationToken token) => repository.GetAsync(caseId, token);

    public async Task<bool> TrySaveAsync(WorkflowCheckpoint checkpoint, long? expectedVersion, CancellationToken token)
    {
        if (!await repository.TrySaveAsync(checkpoint, expectedVersion, token))
            return false;
        if (cache is not null)
            await cache.UpdateAsync(checkpoint.Status, token);
        return true;
    }
}

public sealed record PersistentStatePolicy(TimeSpan SessionLifetime, TimeSpan ApprovalLifetime, TimeSpan CleanupInterval,
    TimeSpan? TerminalHistoryRetention = null);
