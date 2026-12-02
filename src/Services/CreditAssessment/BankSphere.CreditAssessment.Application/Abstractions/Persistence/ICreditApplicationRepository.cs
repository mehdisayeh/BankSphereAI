using BankSphere.CreditAssessment.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.CreditAssessment.Application;

public interface ICreditApplicationRepository
{
    Task AddAsync(CreditApplication application, CancellationToken cancellationToken);
    Task<CreditApplication?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
    Task<CreditStatus?> StatusAsync(Guid id, CancellationToken cancellationToken);
    Task<Page<CreditApplicationSummary>> ListAsync(ListCreditApplicationsQuery request,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken);
}
