using BankSphere.ServiceDefaults;
using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class AttachFraudEvidenceEndpoint
{
    public static void MapAttachFraudEvidence(this RouteGroupBuilder group)
    {
        group.MapPost("/investigations/{id:guid}/evidence",
            async (Guid id, AttachFraudEvidence command, FraudEvidenceHandler handler, HttpContext http, CancellationToken ct) =>
            {
                var details = await handler.Handle(id, command, http.User.BankingActor(), ct);
                return await FraudMutationResponse.CreateAsync(http, details);
            })
            .RequireAuthorization("banking-operator")
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<AttachFraudEvidence>(canRead: FraudMutationResponse.CanReadAsync,
                responseRequiresRead: FraudMutationResponse.ContainsDetails);
    }
}
