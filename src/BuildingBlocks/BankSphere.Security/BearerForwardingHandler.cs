using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace BankSphere.Security;

// Forward the authenticated user's credential only to explicitly configured, trusted banking APIs.
public sealed class BearerForwardingHandler(IHttpContextAccessor accessor, IHostEnvironment environment) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var authorization = accessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrWhiteSpace(authorization))
        {
            if (!environment.IsDevelopment() && accessor.HttpContext?.User.HasClaim(claim => claim.Type == EnterpriseAccess.VerifiedIdentity) == true
                && request.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new HttpRequestException("Banking delegation requires HTTPS.");
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }
        var correlation = accessor.HttpContext?.TraceIdentifier;
        if (correlation is not null) request.Headers.TryAddWithoutValidation("X-Correlation-ID", correlation);
        return base.SendAsync(request, cancellationToken);
    }
}
