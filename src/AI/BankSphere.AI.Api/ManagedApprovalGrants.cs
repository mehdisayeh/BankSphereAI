using System.Security.Claims;
using BankSphere.AI.Application;
using BankSphere.Security;

namespace BankSphere.AI.Api;

internal sealed class ManagedApprovalGrants(IHttpContextAccessor context) : IManagedApprovalGrants
{
    public IReadOnlyCollection<Guid> Cases(string subject, bool write)
    {
        var http = context.HttpContext;
        return http is not null && http.User.FindFirstValue("sub") == subject
            && http.Features.Get<ManagedResourceScope>() is { } scope
            ? scope.Grants.Where(grant => grant.Resource == BankingResource.AiApprovals && grant.Write == write)
                .Select(grant => grant.ResourceId).ToArray()
            : [];
    }
}
