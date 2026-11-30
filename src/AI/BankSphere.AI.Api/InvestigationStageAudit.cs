using System.Security.Claims;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.ServiceDefaults;

namespace BankSphere.AI.Api;

internal sealed class InvestigationStageAudit(IAppendOnlySecurityAudit audit, IHttpContextAccessor accessor, TimeProvider clock) : IInvestigationStageAudit
{
    public Task RecordAsync(InvestigationStageInput input, InvestigationStageResult result, CancellationToken token)
    {
        var http = accessor.HttpContext;
        var model = result.ModelVersion is { Length: > 0 and <= 160 } value
            && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or ':' or '/')
            ? value : "unavailable";
        return audit.AppendAsync(new SecurityAuditRecord(http?.User.FindFirstValue("sub"), $"agent.{input.Stage}",
            input.ExecutionId, input.CaseId, clock.GetUtcNow(), "validated", http?.TraceIdentifier ?? "",
            model, result.EvidenceIds.Count == 0 ? null : result.EvidenceIds[0]), token);
    }
}
