using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.Data.SqlClient;

namespace BankSphere.AI.Infrastructure;

internal sealed partial class SqlAgentState
{
    private const string ExecutionSchema = """
        IF OBJECT_ID(N'dbo.ai_executions', N'U') IS NULL
        BEGIN
            CREATE TABLE dbo.ai_executions (
                execution_id uniqueidentifier PRIMARY KEY, case_id uniqueidentifier NOT NULL,
                state nvarchar(32) NOT NULL, route nvarchar(32), started_at datetimeoffset NULL,
                updated_at datetimeoffset NOT NULL, checkpoint_payload varbinary(max) NOT NULL);
            CREATE INDEX ai_executions_case_history ON dbo.ai_executions(case_id,updated_at DESC,execution_id DESC);
            CREATE INDEX ai_executions_activity ON dbo.ai_executions(started_at,case_id);
            INSERT INTO dbo.ai_executions(execution_id,case_id,state,updated_at,checkpoint_payload)
                SELECT execution_id,case_id,state,updated_at,checkpoint_payload FROM dbo.ai_workflows;
            UPDATE e SET route=a.route FROM dbo.ai_executions e JOIN dbo.ai_approvals a ON a.id=e.execution_id;
        END;
        IF OBJECT_ID(N'dbo.ai_workflow_events', N'U') IS NULL
            CREATE TABLE dbo.ai_workflow_events (
                execution_id uniqueidentifier NOT NULL REFERENCES dbo.ai_executions(execution_id) ON DELETE CASCADE,
                sequence bigint NOT NULL, payload nvarchar(2000) NOT NULL,
                PRIMARY KEY (execution_id,sequence));
        """;

    private async Task SupersedeExecutionAsync(SqlConnection connection, SqlTransaction transaction,
        Guid caseId, Guid executionId, DateTimeOffset now, CancellationToken token)
    {
        await using var find = Command(connection, transaction, """
            SELECT checkpoint_payload FROM dbo.ai_executions
            WHERE case_id=@case AND execution_id=@execution AND state IN ('Running','AwaitingApproval')
            """, ("case", caseId), ("execution", executionId));
        if (await find.ExecuteScalarAsync(token) is not byte[] payload)
            return;
        var checkpoint = Read<WorkflowCheckpoint>("workflow", caseId, payload);
        await WriteExecutionAsync(connection, transaction, checkpoint with
        {
            Status = checkpoint.Status with
            {
                State = WorkflowState.Cancelled, Revision = checkpoint.Status.Revision + 1,
                Failure = "workflow.case_changed", UpdatedAtUtc = now, CurrentStep = "finished"
            },
            LeaseUntilUtc = null,
            Activities = null
        }, token);
    }

    private async Task WriteExecutionAsync(SqlConnection connection, SqlTransaction transaction,
        WorkflowCheckpoint checkpoint, CancellationToken token)
    {
        var status = checkpoint.Status;
        var activities = checkpoint.Activities ?? [];
        // Each checkpoint owns its event sequence range. Replayed decisions never append duplicates.
        WorkflowActivity? transition = status.State switch
        {
            WorkflowState.AwaitingApproval => new("approval.required"),
            WorkflowState.Completed => new("workflow.completed"),
            WorkflowState.Rejected => new("workflow.rejected"),
            WorkflowState.NeedsMoreEvidence => new("workflow.evidence_requested"),
            WorkflowState.Failed => new("workflow.failed"),
            WorkflowState.Cancelled => new("workflow.cancelled"),
            _ => null
        };
        await using var save = Command(connection, transaction, """
            UPDATE dbo.ai_executions SET state=@state,route=@route,updated_at=@updated,checkpoint_payload=@payload
            WHERE execution_id=@execution;
            IF @@ROWCOUNT=0
                INSERT INTO dbo.ai_executions(execution_id,case_id,state,route,started_at,updated_at,checkpoint_payload)
                VALUES (@execution,@case,@state,@route,@started,@updated,@payload);
            """, ("state", status.State.ToString()), ("route", (object?)status.Route?.ToString() ?? DBNull.Value),
            ("updated", status.UpdatedAtUtc), ("execution", status.ExecutionId), ("case", status.CaseId),
            ("started", activities.Any(item => item.Type == "workflow.started") ? status.UpdatedAtUtc : DBNull.Value),
            ("payload", Protect("workflow", status.CaseId, checkpoint)));
        await save.ExecuteNonQueryAsync(token);

        var sequence = checked(status.Revision * 10);
        foreach (var activity in transition is null ? activities : [.. activities, transition])
        {
            var progress = new WorkflowProgressEvent(++sequence, status.ExecutionId, status.CaseId, checkpoint.CorrelationId,
                status.UpdatedAtUtc, activity.Type, status.State, activity.Stage, activity.Tool, IsTerminal(status.State));
            await using var append = Command(connection, transaction, """
                INSERT INTO dbo.ai_workflow_events(execution_id,sequence,payload) VALUES (@id,@sequence,@payload)
                """, ("id", status.ExecutionId), ("sequence", sequence), ("payload", JsonSerializer.Serialize(progress, JsonSerializerOptions.Web)));
            await append.ExecuteNonQueryAsync(token);
        }
    }

    private static bool IsTerminal(WorkflowState state) => state is WorkflowState.Completed or WorkflowState.Rejected
        or WorkflowState.NeedsMoreEvidence or WorkflowState.Failed or WorkflowState.Cancelled;

    public async Task<WorkflowExecutionPage> ListAsync(Guid[] caseIds, bool compliance, WorkflowExecutionQuery query, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT case_id,started_at,checkpoint_payload FROM dbo.ai_executions
            WHERE case_id IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@cases))
              AND (@compliance=1 OR route IS NULL OR route <> 'EnhancedCompliance')
              AND (@state=N'' OR state=@state)
              AND (@hasFrom=0 OR started_at >= @from) AND (@hasTo=0 OR started_at < @to)
            ORDER BY updated_at DESC,execution_id DESC OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY
            """, ("cases", JsonSerializer.Serialize(caseIds)), ("compliance", compliance),
            ("state", query.State?.ToString() ?? ""), ("hasFrom", query.FromUtc.HasValue), ("hasTo", query.ToUtc.HasValue),
            ("from", query.FromUtc ?? DateTimeOffset.UnixEpoch), ("to", query.ToUtc ?? DateTimeOffset.UnixEpoch),
            ("offset", query.Offset), ("take", query.Limit + 1));
        await using var rows = await command.ExecuteReaderAsync(token);
        var items = new List<WorkflowExecutionSummary>(query.Limit);
        while (items.Count < query.Limit && await rows.ReadAsync(token))
            items.Add(ReadExecution(rows).Summary);
        return new(items, await rows.ReadAsync(token) ? query.Offset + query.Limit : null);
    }

    public async Task<WorkflowExecutionDetails?> FindAsync(Guid caseId, Guid executionId, bool compliance, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT case_id,started_at,checkpoint_payload FROM dbo.ai_executions
            WHERE case_id=@case AND execution_id=@id AND (@compliance=1 OR route IS NULL OR route <> 'EnhancedCompliance')
            """, ("case", caseId), ("id", executionId), ("compliance", compliance));
        WorkflowExecutionSummary summary;
        WorkflowCheckpoint checkpoint;
        await using (var rows = await command.ExecuteReaderAsync(token))
        {
            if (!await rows.ReadAsync(token))
                return null;
            (summary, checkpoint) = ReadExecution(rows);
        }

        // Exclude a decision committed after the checkpoint read from this response.
        var approval = await FindAsync(executionId, token);
        if (approval is { DecidedAtUtc: not null } && summary.Status.State == WorkflowState.AwaitingApproval)
            approval = approval with { Status = HumanApprovalStatus.Pending, DecidedAtUtc = null, DecidedBy = null, DecisionCorrelationId = null };
        if (approval is { Status: HumanApprovalStatus.Pending } && approval.ExpiresAtUtc <= clock.GetUtcNow())
            approval = approval with { Status = HumanApprovalStatus.Expired };
        return new(summary, checkpoint.Stages ?? checkpoint.Report?.Stages ?? [],
            approval is null || approval.CheckpointVersion > summary.Status.Revision ? [] : [approval], checkpoint.Report)
        {
            Evidence = checkpoint.Evidence ?? []
        };
    }

    private (WorkflowExecutionSummary Summary, WorkflowCheckpoint Checkpoint) ReadExecution(SqlDataReader row)
    {
        var checkpoint = Read<WorkflowCheckpoint>("workflow", row.GetGuid(0), row.GetFieldValue<byte[]>(2));
        return (new(checkpoint.Status, checkpoint.CaseVersion,
            row.IsDBNull(1) ? null : row.GetFieldValue<DateTimeOffset>(1), checkpoint.CorrelationId), checkpoint);
    }

    public async Task<WorkflowProgressBatch?> ReadEventsAsync(Guid caseId, Guid executionId, bool compliance,
        long after, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT e.state,p.payload FROM dbo.ai_executions e
            OUTER APPLY (
                SELECT TOP (64) stream.sequence,stream.payload FROM dbo.ai_workflow_events stream
                WHERE stream.execution_id=e.execution_id AND stream.sequence>@after
                ORDER BY stream.sequence
            ) p
            WHERE e.case_id=@case AND e.execution_id=@id
              AND (@compliance=1 OR e.route IS NULL OR e.route <> 'EnhancedCompliance')
            ORDER BY p.sequence
            """, ("case", caseId), ("id", executionId), ("after", after), ("compliance", compliance));
        await using var rows = await command.ExecuteReaderAsync(token);
        if (!await rows.ReadAsync(token))
            return null;
        var state = Enum.Parse<WorkflowState>(rows.GetString(0));
        var events = new List<WorkflowProgressEvent>();
        do
        {
            if (!rows.IsDBNull(1))
                events.Add(JsonSerializer.Deserialize<WorkflowProgressEvent>(rows.GetString(1), JsonSerializerOptions.Web)
                    ?? throw new JsonException("Invalid stored workflow event."));
        } while (await rows.ReadAsync(token));
        return new(state, events);
    }
}
