using BankSphere.Customers.Domain;

namespace BankSphere.Customers.Application;

public sealed record ListCustomersQuery(string? Search = null, CustomerType? Type = null, CustomerSegment? Segment = null,
    CustomerStatus? Status = null, KycStatus? KycStatus = null, int PageNumber = 1, int PageSize = 25,
    string Sort = "customerNumber", bool Descending = false);
