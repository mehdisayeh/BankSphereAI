using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed class HumanApprovalService(IApprovalRepository approvals, IFraudReadGateway banking, TimeProvider clock, HumanApprovalGrants grants, IManagedApprovalGrants? managedGrants = null)
{
    public async Task<ApprovalRequestView> GetAsync(Guid id, string actor, bool compliance, CancellationToken token)
    {
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(actor))
            throw new InvestigationWorkflowException(404, "approval.not_found");
        var item = await approvals.FindAsync(id, token) ?? throw new InvestigationWorkflowException(404, "approval.not_found");
        await AuthorizeAsync(item, actor, compliance, token);
        return View(item);
    }

    public async Task<IReadOnlyList<ApprovalRequestView>> PendingAsync(string actor, bool compliance, Guid? before, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(actor))
            throw new InvestigationWorkflowException(403, "approval.forbidden");
        var items = await approvals.ListPendingAsync(Cases(actor), compliance, before, 25, token);
        var allowed = new List<ApprovalRequestView>(items.Count);
        foreach (var item in items)
        {
            try
            {
                await AuthorizeAsync(item, actor, compliance, token);
                allowed.Add(item);
            }
            catch (InvestigationWorkflowException error) when (error.Status is 403 or 404 or 409) { }
        }
        return allowed;
    }

    public async Task<WorkflowDashboard> DashboardAsync(string actor, bool compliance, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken token)
    {
        if (approvals is not IWorkflowDashboardRepository dashboard)
            throw new InvestigationWorkflowException(503, "approval.storage_unavailable");

        return await dashboard.ReadDashboardAsync(await ReadableCasesAsync(actor, null, token), compliance, fromUtc, toUtc, token);
    }

    public async Task<ApprovalAuditPage> AuditAsync(string actor, bool compliance, IReadOnlyCollection<Guid> scope,
        ApprovalAuditFilter filter, CancellationToken token)
    {
        if (approvals is not IApprovalAuditRepository repository)
            throw new InvestigationWorkflowException(503, "approval.storage_unavailable");
        return await repository.ReadAuditAsync(await ReadableCasesAsync(actor, scope, token), compliance, filter, token);
    }

    private async Task<Guid[]> ReadableCasesAsync(string actor, IReadOnlyCollection<Guid>? scope, CancellationToken token)
    {
        var readable = new List<Guid>();
        foreach (var id in Cases(actor).Where(id => id != Guid.Empty && (scope is null || scope.Contains(id))))
        {
            try
            {
                if ((await ReadEvidenceAsync(id, token)).CaseId == id)
                    readable.Add(id);
            }
            catch (InvestigationWorkflowException error) when (error.Status is 403 or 404) { }
        }
        return readable.ToArray();
    }

    public async Task<WorkflowStatus> DecideAsync(Guid id, long version, ApprovalDecision decision, string actor,
        bool human, bool compliance, string correlationId, CancellationToken token)
    {
        if (!human || string.IsNullOrWhiteSpace(actor))
            throw new InvestigationWorkflowException(403, "approval.human_required");
        if (id == Guid.Empty || version < 1 || !Enum.IsDefined(decision))
            throw new InvestigationWorkflowException(400, "approval.invalid_decision");
        var item = await approvals.FindAsync(id, token) ?? throw new InvestigationWorkflowException(404, "approval.not_found");
        var evidence = await AuthorizeAsync(item, actor, compliance, token, write: true);
        if (item.CheckpointVersion != version)
            throw new InvestigationWorkflowException(409, "approval.conflict");
        return await approvals.DecideAsync(item, evidence.CaseVersion, decision, actor, correlationId, token);
    }

    private ApprovalRequestView View(ApprovalRequestView item) =>
        item.Status == HumanApprovalStatus.Pending && item.ExpiresAtUtc <= clock.GetUtcNow()
            ? item with { Status = HumanApprovalStatus.Expired } : item;

    private async Task<FraudCaseEvidence> AuthorizeAsync(ApprovalRequestView item, string actor, bool compliance, CancellationToken token, bool write = false)
    {
        if (!Cases(actor, write).Contains(item.InvestigationId))
            throw new InvestigationWorkflowException(404, "approval.not_found");
        if (item.Route == InvestigationRoute.EnhancedCompliance && !compliance)
            throw new InvestigationWorkflowException(403, "workflow.compliance_approval_required");
        var evidence = await ReadEvidenceAsync(item.InvestigationId, token);
        if (evidence.CaseId != item.InvestigationId)
            throw new InvestigationWorkflowException(404, "approval.not_found");
        return evidence;
    }

    private Guid[] Cases(string subject, bool write = false) =>
        grants.Cases(subject).Concat(managedGrants?.Cases(subject, write) ?? []).Distinct().ToArray();

    private async Task<FraudCaseEvidence> ReadEvidenceAsync(Guid id, CancellationToken token)
    {
        try { return await banking.GetFraudCaseEvidenceAsync(id, token); }
        catch (FraudAnalysisException error)
        {
            throw error.Failure switch
            {
                FraudAnalysisFailure.Forbidden => new InvestigationWorkflowException(403, "approval.forbidden"),
                FraudAnalysisFailure.Missing => new InvestigationWorkflowException(404, "approval.not_found"),
                _ => new InvestigationWorkflowException(503, "approval.case_unavailable")
            };
        }
    }
}

public interface IManagedApprovalGrants
{
    IReadOnlyCollection<Guid> Cases(string subject, bool write);
}

public sealed class HumanApprovalGrants
{
    public Dictionary<string, Guid[]> CasesByInvestigator { get; set; } = new(StringComparer.Ordinal);

    public Guid[] Cases(string subject) => CasesByInvestigator.TryGetValue(subject, out var cases) ? cases : [];
}