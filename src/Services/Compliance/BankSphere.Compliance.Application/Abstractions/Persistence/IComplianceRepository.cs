using BankSphere.Compliance.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.Compliance.Application;

public interface IComplianceRepository
{
    Task AddAsync(ComplianceCase complianceCase, CancellationToken cancellationToken);
    Task<Page<ComplianceCaseSummary>> ListAsync(ListComplianceCasesQuery request,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
    Task<ComplianceCase?> FindAsync(Guid id, CancellationToken cancellationToken);
}
