using BankSphere.ServiceDefaults;
using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class RequestFraudReviewEndpoint
{
    public static void MapRequestFraudReview(this RouteGroupBuilder group)
    {
        group.MapPost("/investigations/{id:guid}/reviews",
            async (Guid id, RequestFraudReview command, RequestFraudReviewHandler handler, HttpContext http, CancellationToken ct) =>
            {
                var details = await handler.Handle(id, command, http.User.BankingActor(), ct);
                return await FraudMutationResponse.CreateAsync(http, details);
            })
            .RequireAuthorization("banking-operator")
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<RequestFraudReview>(canRead: FraudMutationResponse.CanReadAsync,
                responseRequiresRead: FraudMutationResponse.ContainsDetails);
    }
}
