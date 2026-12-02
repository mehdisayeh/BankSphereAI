using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed record WorkflowExecutionQuery(WorkflowState? State, DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc, int Offset, int Limit);

public sealed record WorkflowActivity(string Type, string? Stage = null, string? Tool = null);

public sealed record WorkflowProgressBatch(WorkflowState State, IReadOnlyList<WorkflowProgressEvent> Events);

public interface IWorkflowExecutionHistory
{
    Task<WorkflowExecutionPage> ListAsync(Guid[] caseIds, bool compliance, WorkflowExecutionQuery query, CancellationToken token);
    Task<WorkflowExecutionDetails?> FindAsync(Guid caseId, Guid executionId, bool compliance, CancellationToken token);
    Task<WorkflowProgressBatch?> ReadEventsAsync(Guid caseId, Guid executionId, bool compliance,
        long after, CancellationToken token);
}
