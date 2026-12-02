using BankSphere.ServiceDefaults;
using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class RecordFraudDecisionEndpoint
{
    public static void MapRecordFraudDecision(this RouteGroupBuilder group)
    {
        group.MapPost("/investigations/{id:guid}/decisions",
            async (Guid id, RecordFraudDecision command, RecordFraudDecisionHandler handler, HttpContext http, CancellationToken ct) =>
            {
                var details = await handler.Handle(id, command, http.User.BankingActor(), ct);
                return await FraudMutationResponse.CreateAsync(http, details);
            })
            .RequireAuthorization("fraud-reviewer")
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<RecordFraudDecision>(canRead: FraudMutationResponse.CanReadAsync,
                responseRequiresRead: FraudMutationResponse.ContainsDetails);
    }
}
