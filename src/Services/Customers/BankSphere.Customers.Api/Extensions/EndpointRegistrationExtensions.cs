using BankSphere.Customers.Infrastructure;
using BankSphere.Customers.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.Customers.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Customers.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("customers", "banking-reader", new
        {
            customerTypes = Values<CustomerType>(), customerSegments = Values<CustomerSegment>(), customerStatuses = Values<CustomerStatus>(),
            kycStatuses = Values<KycStatus>(), employmentStatuses = Values<EmploymentStatus>(),
            riskLevels = Values<CustomerRiskLevel>(), countries = Guard.SupportedCountries
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var customersGroup = app.MapGroup("").RequireBankingResources();
        customersGroup.MapOperationalAudit<CustomersDbContext>("customers", "customer", BankingResource.Customers, "banking-reader");
        customersGroup.MapDashboard();
        customersGroup.MapCreateCustomer();
        customersGroup.MapListCustomers();
        customersGroup.MapGetCustomerById();
        customersGroup.MapUpdateCustomerContact();
        customersGroup.MapGetCustomerEligibility();
    }
}
