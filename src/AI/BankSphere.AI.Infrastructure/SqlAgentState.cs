using System.Text;
using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace BankSphere.AI.Infrastructure;

internal sealed partial class SqlAgentState(SqlStateConnection source, IDataProtectionProvider protection,
    PersistentStatePolicy policy, TimeProvider clock) : IWorkflowStateRepository, IApprovalRepository, IApprovalAuditRepository, IWorkflowDashboardRepository, IWorkflowExecutionHistory, IAgentSessionRepository, IDisposable
{
    private readonly SemaphoreSlim initialization = new(1, 1);
    private volatile bool initialized;

    internal async Task ProbeAsync(CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = new SqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(token);
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqlConnection(source.ConnectionString);
        try
        {
            await connection.OpenAsync(token);
            if (initialized)
                return connection;
            await initialization.WaitAsync(token);
            try
            {
                if (!initialized)
                {
                    await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token);
                    await using var schema = new SqlCommand("""
                        DECLARE @lock int;
                        EXEC @lock = sys.sp_getapplock @Resource=N'BankSphereAI.State.Schema.V1',
                            @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
                        IF @lock < 0 THROW 50001, 'AI state schema lock unavailable.', 1;
                        IF OBJECT_ID(N'dbo.ai_workflows', N'U') IS NULL
                            CREATE TABLE dbo.ai_workflows (
                                case_id uniqueidentifier PRIMARY KEY, execution_id uniqueidentifier NOT NULL UNIQUE,
                                revision bigint NOT NULL, state nvarchar(32) NOT NULL, updated_at datetimeoffset NOT NULL,
                                checkpoint_payload varbinary(max) NOT NULL);
                        IF OBJECT_ID(N'dbo.ai_approvals', N'U') IS NULL
                        BEGIN
                            CREATE TABLE dbo.ai_approvals (
                                id uniqueidentifier PRIMARY KEY, case_id uniqueidentifier NOT NULL, revision bigint NOT NULL,
                                route nvarchar(32) NOT NULL, recommendation nvarchar(32) NOT NULL, created_at datetimeoffset NOT NULL,
                                expires_at datetimeoffset NOT NULL, decision nvarchar(32), decided_by nvarchar(256),
                                decided_at datetimeoffset, correlation_id nvarchar(64), decided_status varbinary(max));
                            CREATE INDEX ai_approvals_pending ON dbo.ai_approvals(case_id, id, expires_at) WHERE decision IS NULL;
                        END;
                        IF OBJECT_ID(N'dbo.ai_sessions', N'U') IS NULL
                        BEGIN
                            CREATE TABLE dbo.ai_sessions (
                                id uniqueidentifier PRIMARY KEY, owner nvarchar(256) COLLATE Latin1_General_100_BIN2 NOT NULL,
                                revision bigint NOT NULL, created_at datetimeoffset NOT NULL, expires_at datetimeoffset NOT NULL,
                                messages varbinary(max) NOT NULL);
                            CREATE INDEX ai_sessions_expiry ON dbo.ai_sessions(expires_at);
                        END;
                        IF COL_LENGTH('dbo.ai_sessions', 'title') IS NULL
                        BEGIN
                            ALTER TABLE dbo.ai_sessions ADD title nvarchar(120) NOT NULL DEFAULT N'New conversation',
                                last_activity datetimeoffset NULL, message_count int NULL;
                            EXEC(N'CREATE INDEX ai_sessions_owner_activity ON dbo.ai_sessions(owner,last_activity DESC,id DESC)');
                        END;
                        """ + ExecutionSchema, connection, transaction);
                    await schema.ExecuteNonQueryAsync(token);
                    await transaction.CommitAsync(token);
                    initialized = true;
                }
            }
            finally { initialization.Release(); }
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<WorkflowCheckpoint?> GetAsync(Guid caseId, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, "SELECT checkpoint_payload FROM dbo.ai_workflows WHERE case_id=@id", ("id", caseId));
        return await command.ExecuteScalarAsync(token) is byte[] bytes ? Read<WorkflowCheckpoint>("workflow", caseId, bytes) : null;
    }

    public async Task<bool> TrySaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken token)
    {
        if (checkpoint.Status.Revision != (expectedRevision ?? 0) + 1)
            throw new InvestigationWorkflowException(409, "workflow.invalid_transition");
        await using var connection = await OpenAsync(token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token);
        if (!await WriteCheckpointAsync(connection, transaction, checkpoint, expectedRevision, token))
            return false;
        if (checkpoint.Status.State == WorkflowState.AwaitingApproval && checkpoint.Report is { } report)
        {
            await using var approval = Command(connection, transaction, """
                INSERT INTO dbo.ai_approvals (id,case_id,revision,route,recommendation,created_at,expires_at)
                VALUES (@id,@case,@version,@route,@recommendation,@created,@expires)
                """, ("id", checkpoint.Status.ExecutionId), ("case", checkpoint.Status.CaseId),
                ("version", checkpoint.Status.Revision), ("route", report.Route.ToString()),
                ("recommendation", report.NextStep.ToString()), ("created", checkpoint.Status.UpdatedAtUtc),
                ("expires", checkpoint.Status.UpdatedAtUtc + policy.ApprovalLifetime));
            await approval.ExecuteNonQueryAsync(token);
        }
        await transaction.CommitAsync(token);
        return true;
    }

    private async Task<bool> WriteCheckpointAsync(SqlConnection connection, SqlTransaction transaction,
        WorkflowCheckpoint checkpoint, long? expected, CancellationToken token)
    {
        const string insert = """
            INSERT INTO dbo.ai_workflows (case_id,execution_id,revision,state,updated_at,checkpoint_payload)
            OUTPUT inserted.execution_id
            SELECT @id,@execution,@revision,@state,@updated,@payload
            WHERE NOT EXISTS (SELECT 1 FROM dbo.ai_workflows WITH (UPDLOCK,HOLDLOCK) WHERE case_id=@id)
            """;
        const string update = """
            UPDATE dbo.ai_workflows SET execution_id=@execution,revision=@revision,state=@state,updated_at=@updated,checkpoint_payload=@payload
            OUTPUT deleted.execution_id
            WHERE case_id=@id AND revision=@expected
            """;
        var status = checkpoint.Status;
        await using var command = Command(connection, transaction, expected is null ? insert : update,
            ("id", status.CaseId), ("execution", status.ExecutionId), ("revision", status.Revision),
            ("state", status.State.ToString()), ("updated", status.UpdatedAtUtc), ("expected", expected ?? 0),
            ("payload", Protect("workflow", status.CaseId, checkpoint)));
        if (await command.ExecuteScalarAsync(token) is not Guid previousExecution)
            return false;
        if (previousExecution != status.ExecutionId)
            await SupersedeExecutionAsync(connection, transaction, status.CaseId, previousExecution, status.UpdatedAtUtc, token);
        await WriteExecutionAsync(connection, transaction, checkpoint, token);
        return true;
    }

    private const string ApprovalColumns = """
        a.id,a.case_id,a.revision,a.route,a.recommendation,a.created_at,a.expires_at,
        a.decision,a.decided_by,a.decided_at,a.correlation_id,a.decided_status
        """;

    public async Task<ApprovalRequestView?> FindAsync(Guid id, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, $"SELECT {ApprovalColumns} FROM dbo.ai_approvals a WHERE a.id=@id", ("id", id));
        await using var rows = await command.ExecuteReaderAsync(token);
        return await rows.ReadAsync(token) ? ReadApproval(rows) : null;
    }

    public async Task<IReadOnlyList<ApprovalRequestView>> ListPendingAsync(Guid[] caseIds, bool compliance, Guid? before, int limit, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, $"""
            SELECT TOP (@limit) {ApprovalColumns} FROM dbo.ai_approvals a JOIN dbo.ai_workflows w ON a.id=w.execution_id
            WHERE a.case_id IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@cases)) AND a.decision IS NULL AND a.expires_at > @now AND w.revision=a.revision AND w.state='AwaitingApproval'
            AND (@compliance = 1 OR a.route <> 'EnhancedCompliance') AND (@paged = 0 OR a.id < @before) ORDER BY a.id DESC
            """, ("cases", JsonSerializer.Serialize(caseIds)), ("compliance", compliance), ("now", clock.GetUtcNow()), ("paged", before is not null), ("before", before ?? Guid.Empty), ("limit", limit));
        await using var rows = await command.ExecuteReaderAsync(token);
        var list = new List<ApprovalRequestView>();
        while (await rows.ReadAsync(token))
            list.Add(ReadApproval(rows));
        return list;
    }

    public async Task<WorkflowDashboard> ReadDashboardAsync(Guid[] caseIds, bool compliance, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT w.state, COUNT_BIG(*), SUM(CONVERT(bigint, CASE WHEN w.state='AwaitingApproval'
                AND a.decision IS NULL AND a.expires_at > @now THEN 1 ELSE 0 END))
            FROM dbo.ai_workflows w
            LEFT JOIN dbo.ai_approvals a ON a.id=w.execution_id AND a.case_id=w.case_id AND a.revision=w.revision
            WHERE w.case_id IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@cases))
                AND (@compliance=1 OR a.route IS NULL OR a.route <> 'EnhancedCompliance')
            GROUP BY w.state ORDER BY w.state;
            SELECT DATEDIFF(day,@anchor,started_at), COUNT_BIG(*)
            FROM dbo.ai_executions
            WHERE started_at >= @from AND started_at < @to
                AND case_id IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@cases))
                AND (@compliance=1 OR route IS NULL OR route <> 'EnhancedCompliance')
            GROUP BY DATEDIFF(day,@anchor,started_at);
            """, ("cases", JsonSerializer.Serialize(caseIds)), ("compliance", compliance), ("now", clock.GetUtcNow()),
            ("from", fromUtc), ("to", toUtc), ("anchor", new DateTimeOffset(fromUtc.UtcDateTime.Date, TimeSpan.Zero)));
        await using var rows = await command.ExecuteReaderAsync(token);
        var workflows = new List<WorkflowStateCount>();
        long pending = 0;
        while (await rows.ReadAsync(token))
        {
            workflows.Add(new(rows.GetString(0), rows.GetInt64(1)));
            pending += rows.GetInt64(2);
        }
        await rows.NextResultAsync(token);
        var starts = new Dictionary<int, long>();
        while (await rows.ReadAsync(token))
            starts.Add(rows.GetInt32(0), rows.GetInt64(1));
        return new(workflows, pending, starts);
    }

    public async Task<WorkflowStatus> DecideAsync(ApprovalRequestView requested, long caseVersion, ApprovalDecision decision,
        string actor, string correlationId, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token);
        ApprovalRequestView approval;
        byte[]? result;
        await using (var read = Command(connection, transaction,
            $"SELECT {ApprovalColumns} FROM dbo.ai_approvals a WITH (UPDLOCK,HOLDLOCK) WHERE a.id=@id", ("id", requested.Id)))
        await using (var rows = await read.ExecuteReaderAsync(token))
        {
            if (!await rows.ReadAsync(token))
                throw Failure(404, "approval.not_found");
            approval = ReadApproval(rows);
            result = rows.IsDBNull(11) ? null : rows.GetFieldValue<byte[]>(11);
        }
        if (approval.CheckpointVersion != requested.CheckpointVersion)
            throw Failure(409, "approval.conflict");
        var outcome = decision switch
        {
            ApprovalDecision.Approve => HumanApprovalStatus.Approved,
            ApprovalDecision.Reject => HumanApprovalStatus.Rejected,
            ApprovalDecision.RequestMoreEvidence => HumanApprovalStatus.EvidenceRequested,
            _ => throw Failure(400, "approval.invalid_decision")
        };
        if (approval.Status != HumanApprovalStatus.Pending)
        {
            if (approval.Status != outcome || approval.DecidedBy != actor || result is null)
                throw Failure(409, "approval.conflict");
            return Read<WorkflowStatus>("decision", approval.Id, result);
        }
        var now = clock.GetUtcNow();
        if (approval.ExpiresAtUtc <= now)
            throw Failure(410, "approval.expired");
        await using var workflow = Command(connection, transaction, "SELECT checkpoint_payload FROM dbo.ai_workflows WITH (UPDLOCK,HOLDLOCK) WHERE case_id=@id",
            ("id", approval.InvestigationId));
        if (await workflow.ExecuteScalarAsync(token) is not byte[] bytes)
            throw Failure(404, "workflow.not_found");
        var checkpoint = Read<WorkflowCheckpoint>("workflow", approval.InvestigationId, bytes);
        if (string.IsNullOrWhiteSpace(checkpoint.RequestedBy) || string.Equals(checkpoint.RequestedBy, actor, StringComparison.Ordinal))
            throw Failure(403, "approval.separation_of_duties");
        if (checkpoint.CaseVersion != caseVersion)
            throw Failure(409, "workflow.case_changed");
        if (checkpoint.Status.ExecutionId != approval.WorkflowId || checkpoint.Status.Revision != approval.CheckpointVersion
            || checkpoint.Status.State != WorkflowState.AwaitingApproval || checkpoint.Report is null)
            throw Failure(409, "approval.conflict");
        // Recheck after waiting for locks so a decision cannot slip through the expiry boundary.
        now = clock.GetUtcNow();
        if (approval.ExpiresAtUtc <= now)
            throw Failure(410, "approval.expired");
        var next = outcome switch
        {
            HumanApprovalStatus.Approved => WorkflowState.Completed,
            HumanApprovalStatus.Rejected => WorkflowState.Rejected,
            _ => WorkflowState.NeedsMoreEvidence
        };
        var status = checkpoint.Status with { State = next, Revision = checkpoint.Status.Revision + 1,
            UpdatedAtUtc = now, CurrentStep = next == WorkflowState.NeedsMoreEvidence ? "evidence_resolution" : "finished" };
        if (!await WriteCheckpointAsync(connection, transaction, checkpoint with { Status = status, DecidedBy = actor, Activities = null },
            checkpoint.Status.Revision, token))
            throw Failure(409, "approval.conflict");
        await using var save = Command(connection, transaction, """
            UPDATE dbo.ai_approvals SET decision=@decision,decided_by=@actor,decided_at=@now,correlation_id=@correlation,
                decided_status=@payload WHERE id=@id
            """, ("decision", outcome.ToString()), ("actor", actor), ("now", now), ("correlation", correlationId),
            ("payload", Protect("decision", approval.Id, status)), ("id", approval.Id));
        await save.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return status;
    }

    public async Task<ApprovalAuditPage> ReadAuditAsync(Guid[] caseIds, bool compliance, ApprovalAuditFilter filter, CancellationToken token)
    {
        if (caseIds.Length == 0) return new([], null);
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT id, case_id, decided_by, decision, decided_at, correlation_id
            FROM dbo.ai_approvals
            WHERE case_id IN (SELECT TRY_CONVERT(uniqueidentifier,[value]) FROM OPENJSON(@cases))
                AND decision IS NOT NULL AND decided_by IS NOT NULL AND decided_at IS NOT NULL AND correlation_id IS NOT NULL
                AND (@compliance=1 OR route<>@enhanced)
                AND (@actor IS NULL OR decided_by=@actor)
                AND (@entity IS NULL OR id=@entity)
                AND (@action IS NULL OR CONCAT(N'approval.',decision)=@action)
                AND (@from IS NULL OR decided_at>=@from)
                AND (@to IS NULL OR decided_at<=@to)
                AND (@correlation IS NULL OR correlation_id=@correlation)
            ORDER BY decided_at DESC, id
            OFFSET @offset ROWS FETCH NEXT @count ROWS ONLY
            """, ("cases", JsonSerializer.Serialize(caseIds)), ("compliance", compliance),
            ("enhanced", nameof(InvestigationRoute.EnhancedCompliance)), ("actor", (object?)filter.Actor ?? DBNull.Value), ("entity", (object?)filter.Entity ?? DBNull.Value),
            ("action", (object?)filter.Action ?? DBNull.Value), ("from", (object?)filter.From ?? DBNull.Value), ("to", (object?)filter.To ?? DBNull.Value), ("correlation", (object?)filter.Correlation ?? DBNull.Value),
            ("offset", filter.Offset), ("count", filter.Limit + 1));
        await using var rows = await command.ExecuteReaderAsync(token);
        var items = new List<ApprovalAuditEntry>();
        while (await rows.ReadAsync(token))
        {
            var id = rows.GetGuid(0);
            var outcome = rows.GetString(3);
            items.Add(new(id, rows.GetString(2), "ai-approvals", "approval." + outcome, "approval", id, rows.GetGuid(1),
                rows.GetFieldValue<DateTimeOffset>(4), "succeeded", rows.GetString(5), "Pending", outcome));
        }
        return new(items.Take(filter.Limit).ToArray(), items.Count > filter.Limit ? filter.Offset + filter.Limit : null);
    }

    private static ApprovalRequestView ReadApproval(SqlDataReader row) => new(row.GetGuid(0), row.GetGuid(1), row.GetGuid(0),
        row.GetInt64(2), Enum.Parse<InvestigationRoute>(row.GetString(3)), Enum.Parse<InvestigationNextStep>(row.GetString(4)),
        row.IsDBNull(7) ? HumanApprovalStatus.Pending : Enum.Parse<HumanApprovalStatus>(row.GetString(7)),
        row.GetFieldValue<DateTimeOffset>(5), row.GetFieldValue<DateTimeOffset>(6), row.IsDBNull(8) ? null : row.GetString(8),
        row.IsDBNull(9) ? null : row.GetFieldValue<DateTimeOffset>(9), row.IsDBNull(10) ? null : row.GetString(10));

    public async Task CreateAsync(AgentSession session, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var insert = Command(connection, null, """
            INSERT INTO dbo.ai_sessions (id,owner,revision,created_at,expires_at,messages,title,last_activity,message_count)
            VALUES (@id,@owner,@revision,@created,@expires,@messages,@title,@activity,@count)
            """, ("id", session.Id), ("owner", session.AuthorizedUserId), ("revision", session.Revision),
            ("created", session.CreatedAtUtc), ("expires", session.ExpiresAtUtc), ("title", session.Title),
            ("activity", session.LastActivityAtUtc ?? session.CreatedAtUtc), ("count", session.Messages.Count),
            ("messages", Protect("session", session.Id, session.Messages)));
        await insert.ExecuteNonQueryAsync(token);
    }

    public async Task<AgentSession?> GetAsync(Guid id, string owner, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var query = Command(connection, null, """
            SELECT revision,created_at,expires_at,messages,title,COALESCE(last_activity,created_at) FROM dbo.ai_sessions WHERE id=@id AND owner=@owner AND DATALENGTH(owner)=DATALENGTH(@owner) AND expires_at>@now
            """, ("id", id), ("owner", owner), ("now", clock.GetUtcNow()));
        await using var rows = await query.ExecuteReaderAsync(token);
        return await rows.ReadAsync(token) ? new AgentSession(id, owner, rows.GetInt64(0), rows.GetFieldValue<DateTimeOffset>(1),
            rows.GetFieldValue<DateTimeOffset>(2), Read<AgentSessionMessage[]>("session", id, rows.GetFieldValue<byte[]>(3)))
            { Title = rows.GetString(4), LastActivityAtUtc = rows.GetFieldValue<DateTimeOffset>(5) } : null;
    }

    public async Task<bool> TryUpdateAsync(AgentSession session, long expectedRevision, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var update = Command(connection, null, """
            UPDATE dbo.ai_sessions SET revision=@revision,messages=@messages,title=@title,last_activity=@activity,message_count=@count
            WHERE id=@id AND owner=@owner AND DATALENGTH(owner)=DATALENGTH(@owner) AND revision=@expected AND expires_at>@now
            """, ("id", session.Id), ("owner", session.AuthorizedUserId), ("expected", expectedRevision),
            ("revision", session.Revision), ("now", clock.GetUtcNow()), ("title", session.Title),
            ("activity", session.LastActivityAtUtc ?? session.CreatedAtUtc), ("count", session.Messages.Count), ("messages", Protect("session", session.Id, session.Messages)));
        return await update.ExecuteNonQueryAsync(token) == 1;
    }

    public async Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var delete = Command(connection, null, """
            DELETE FROM dbo.ai_sessions WHERE id IN
                (SELECT TOP (1000) id FROM dbo.ai_sessions WHERE expires_at<=@now ORDER BY expires_at)
            """, ("now", now));
        return await delete.ExecuteNonQueryAsync(token);
    }

    internal async Task PurgeTerminalHistoryAsync(DateTimeOffset cutoff, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var delete = Command(connection, null, """
            DELETE TOP (1000) a FROM dbo.ai_approvals a
            WHERE COALESCE(a.decided_at,a.expires_at) <= @cutoff
              AND NOT EXISTS (SELECT 1 FROM dbo.ai_workflows w WHERE w.execution_id=a.id
                  AND w.state IN ('Running','AwaitingApproval','NeedsMoreEvidence'));
            DELETE TOP (1000) w FROM dbo.ai_workflows w
            WHERE w.updated_at <= @cutoff AND w.state IN ('Completed','Rejected','Failed','Cancelled')
              AND NOT EXISTS (SELECT 1 FROM dbo.ai_approvals a WHERE a.id=w.execution_id);
            DELETE TOP (1000) e FROM dbo.ai_executions e
            WHERE e.updated_at <= @cutoff
              AND NOT EXISTS (SELECT 1 FROM dbo.ai_workflows w WHERE w.execution_id=e.execution_id)
              AND NOT EXISTS (SELECT 1 FROM dbo.ai_approvals a WHERE a.id=e.execution_id);
            """, ("cutoff", cutoff));
        await delete.ExecuteNonQueryAsync(token);
    }

    private byte[] Protect<T>(string purpose, Guid id, T value) =>
        protection.CreateProtector($"banksphere.state.v1:{purpose}:{id:D}").Protect(JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web));

    private T Read<T>(string purpose, Guid id, byte[] value) =>
        JsonSerializer.Deserialize<T>(protection.CreateProtector($"banksphere.state.v1:{purpose}:{id:D}").Unprotect(value), JsonSerializerOptions.Web)
        ?? throw new JsonException("Invalid stored state.");

    private static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql,
        params (string Name, object Value)[] arguments)
    {
        var command = new SqlCommand(sql, connection, transaction);
        foreach (var (name, value) in arguments)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static InvestigationWorkflowException Failure(int status, string code) => new(status, code);

    public void Dispose() => initialization.Dispose();
}
