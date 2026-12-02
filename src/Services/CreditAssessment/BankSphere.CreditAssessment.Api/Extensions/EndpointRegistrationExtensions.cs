using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.CreditAssessment.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.CreditAssessment.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.CreditAssessment.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("creditassessment", BankingSecurity.CreditReferencePolicy, new
        {
            statuses = Values<CreditApplicationStatus>(), recommendations = Values<CreditDecisionRecommendation>(),
            products = Catalog(app, "CreditProducts", new ReferenceValue("DEMO-CREDIT", "Synthetic credit product", Currency: "EUR"))
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var creditapplicationsGroup = app.MapGroup("").RequireBankingResources();
        creditapplicationsGroup.MapOperationalAudit<CreditAssessmentDbContext>("credit", "credit-application", BankingResource.CreditApplications, "banking-reader", "credit-officer");
        creditapplicationsGroup.MapDashboard();
        creditapplicationsGroup.MapOperationalWorkflow();
        creditapplicationsGroup.MapSubmitCreditApplication();
        creditapplicationsGroup.MapGetCreditApplicationStatus();
        creditapplicationsGroup.MapListCreditApplications();
    }
}
