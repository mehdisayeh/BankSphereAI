using BankSphere.FraudInvestigation.Domain;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using static BankSphere.ServiceDefaults.BankingReferenceData;
using BankSphere.FraudInvestigation.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        app.MapBankingReference("fraudinvestigation", BankingSecurity.FraudReferencePolicy, new
        {
            statuses = Values<InvestigationStatus>(), severities = Values<FraudSeverity>(), decisions = Values<FraudDecisionClassification>(),
            categories = Catalog(app, "FraudCategories", new ReferenceValue("VELOCITY", "Synthetic velocity case"))
        });
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var investigationsGroup = app.MapGroup("").RequireBankingResources();
        investigationsGroup.MapDashboard();
        investigationsGroup.MapOperationalWorkflow();
        investigationsGroup.MapOpenFraudInvestigation();
        investigationsGroup.MapGetFraudInvestigation();
        investigationsGroup.MapListFraudInvestigations();
        investigationsGroup.MapRequestFraudReview();
        investigationsGroup.MapAttachFraudEvidence();
        investigationsGroup.MapRecordFraudDecision();
    }
}
