using BankSphere.Customers.Domain;

namespace BankSphere.Customers.Application;

public sealed record CustomerSummary(Guid Id, string CustomerNumber, string DisplayName, CustomerType Type,
    CustomerSegment Segment, CustomerStatus Status, KycStatus KycStatus);
