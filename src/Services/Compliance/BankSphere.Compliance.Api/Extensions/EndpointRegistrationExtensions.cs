using BankSphere.Compliance.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Compliance.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var compliancecasesGroup = app.MapGroup("").RequireBankingResources();
        compliancecasesGroup.MapOperationalWorkflow();
        compliancecasesGroup.MapOpenComplianceCase();
        compliancecasesGroup.MapGetComplianceCase();
        compliancecasesGroup.MapListComplianceCases();
    }
}
