using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

internal static class FraudMutationResponse
{
    internal static async Task<IResult> CreateAsync(HttpContext http, FraudDetails details)
    {
        return await CanReadAsync(http, details.Id)
            ? Results.Ok(details)
            : Results.Ok(new WorkflowUpdated(details.Id, details.Version));
    }

    internal static bool ContainsDetails(IResult response) => response is IValueHttpResult { Value: FraudDetails };

    internal static async Task<bool> CanReadAsync(HttpContext http, Guid id) =>
        (!http.User.HasClaim(claim => claim.Type == EnterpriseAccess.VerifiedIdentity) || http.User.IsInRole("fraud-reviewer"))
        && await http.CanReadBankingResourceAsync(BankingResource.FraudCases, id);
}
