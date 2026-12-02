using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;
using Microsoft.AspNetCore.Authorization;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

internal static class FraudMutationResponse
{
    internal static async Task<IResult> CreateAsync(HttpContext http, FraudDetails details)
    {
        if (http.HasBankingReadGrant(BankingResource.FraudCases, details.Id)
            && (!http.User.HasClaim(claim => claim.Type == EnterpriseAccess.VerifiedIdentity)
                || http.User.IsInRole("fraud-reviewer")))
        {
            var authorization = http.RequestServices.GetRequiredService<IAuthorizationService>();
            if ((await authorization.AuthorizeAsync(http.User, "banking-reader")).Succeeded)
                return Results.Ok(details);
        }

        return Results.Ok(new WorkflowUpdated(details.Id, details.Version));
    }
}
