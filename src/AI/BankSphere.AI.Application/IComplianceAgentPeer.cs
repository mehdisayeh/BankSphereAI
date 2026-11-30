using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public interface IComplianceAgentPeer
{
    Task<ComplianceAssessment> AssessAsync(ComplianceAssessmentRequest request, CancellationToken token);
}
