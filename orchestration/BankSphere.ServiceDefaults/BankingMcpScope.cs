using System.Security.Claims;
using Microsoft.Extensions.Configuration;

namespace BankSphere.ServiceDefaults;

/// <summary>Reads operator-provisioned resource grants for narrowly scoped delegated endpoints.</summary>
public static class BankingMcpScope
{
    public static bool Allows(ClaimsPrincipal caller, IConfiguration settings, string resource, Guid id)
    {
        var subject = caller.FindFirstValue("sub");
        return id != Guid.Empty && !string.IsNullOrWhiteSpace(subject) && !subject.Contains(':', StringComparison.Ordinal)
            && settings.GetSection($"BankingMcp:Grants:{subject}:{resource}").GetChildren()
                .Any(grant => Guid.TryParse(grant.Value, out var scopedId) && scopedId == id);
    }
}
