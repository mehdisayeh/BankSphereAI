using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public interface IInvestigationStageAudit
{
    Task RecordAsync(InvestigationStageInput input, InvestigationStageResult result, CancellationToken token);
}
