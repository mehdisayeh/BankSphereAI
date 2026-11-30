using BankSphere.Customers.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Customers.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var customersGroup = app.MapGroup("").RequireBankingResources();
        customersGroup.MapCreateCustomer();
        customersGroup.MapListCustomers();
        customersGroup.MapGetCustomerById();
        customersGroup.MapUpdateCustomerContact();
        customersGroup.MapGetCustomerEligibility();
    }
}
