using BankSphere.FraudInvestigation.Api.Endpoints;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Extensions;

public static class EndpointRegistrationExtensions
{
    public static void MapBankingEndpoints(this WebApplication app)
    {
        // Keep full route templates: prefixed groups append a slash to collection routes.
        var investigationsGroup = app.MapGroup("").RequireBankingResources();
        investigationsGroup.MapOperationalWorkflow();
        investigationsGroup.MapOpenFraudInvestigation();
        investigationsGroup.MapGetFraudInvestigation();
        investigationsGroup.MapListFraudInvestigations();
        investigationsGroup.MapRequestFraudReview();
        investigationsGroup.MapAttachFraudEvidence();
        investigationsGroup.MapRecordFraudDecision();
    }
}
