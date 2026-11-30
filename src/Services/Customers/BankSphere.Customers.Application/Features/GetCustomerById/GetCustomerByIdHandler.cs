using BankSphere.SharedKernel;

namespace BankSphere.Customers.Application;

public sealed class GetCustomerByIdHandler(ICustomerRepository repository)
{
    public async Task<CustomerDetails> Handle(Guid id, CancellationToken cancellationToken) => CustomerDetails.From(
        await repository.FindAsync(Guard.Id(id, "Customer"), cancellationToken) ?? throw new BusinessException("customer.not_found", "Customer does not exist.", FailureKind.NotFound));

    public async Task<CustomerFraudRisk> GetFraudRiskAsync(Guid id, CancellationToken cancellationToken)
    {
        var customer = await repository.FindAsync(Guard.Id(id, "Customer"), cancellationToken)
            ?? throw new BusinessException("customer.not_found", "Customer does not exist.", FailureKind.NotFound);
        var latest = customer.RiskProfiles.OrderByDescending(profile => profile.AssessedAtUtc).ThenBy(profile => profile.Id).FirstOrDefault();
        return new CustomerFraudRisk(customer.Id, customer.KycStatus.ToString(), latest?.Id, latest?.Level.ToString(), latest?.ReassessAtUtc);
    }
}

public sealed record CustomerFraudRisk(Guid CustomerId, string KycStatus, Guid? RiskProfileId, string? RiskLevel,
    DateTimeOffset? ReassessAtUtc);
