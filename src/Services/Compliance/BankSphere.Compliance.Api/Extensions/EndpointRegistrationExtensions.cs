using BankSphere.Compliance.Infrastructure;
using BankSphere.Compliance.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.Compliance.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.Compliance.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("compliance", "compliance-officer", new
        {
            caseTypes = Values<ComplianceCaseType>(), statuses = Values<ComplianceStatus>(), riskClassifications = Values<RiskClassification>(),
            jurisdictions = Guard.SupportedCountries, screeningTypes = ComplianceCase.SupportedScreeningTypes
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var compliancecasesGroup = app.MapGroup("").RequireBankingResources();
        compliancecasesGroup.MapOperationalAudit<ComplianceDbContext>("compliance", "compliance-case", BankingResource.ComplianceCases, "compliance-officer");
        compliancecasesGroup.MapDashboard();
        compliancecasesGroup.MapOperationalWorkflow();
        compliancecasesGroup.MapOpenComplianceCase();
        compliancecasesGroup.MapGetComplianceCase();
        compliancecasesGroup.MapListComplianceCases();
    }
}
