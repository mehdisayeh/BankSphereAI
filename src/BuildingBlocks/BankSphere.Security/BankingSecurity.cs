using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Claims;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace BankSphere.Security;

public static class BankingSecurity
{
    public const string DefaultAuthority = "https://localhost:7100/";
    public const string DefaultAudience = "banksphere";
    public const string FraudReferencePolicy = "fraud-reference-data";
    public const string CreditReferencePolicy = "credit-reference-data";
    public const string SessionClient = "banksphere-identity-sessions";

    public static IServiceCollection AddBankingSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var mode = configuration["Authentication:Mode"] ?? "BankSphere";
        if (mode is not ("BankSphere" or "Entra"))
            throw new InvalidOperationException("Unsupported banking authentication mode.");
        EnterpriseAccess? enterprise = null;
        if (mode == "Entra")
        {
            enterprise = configuration.GetSection("Authentication:Entra").Get<EnterpriseAccess>() ?? new EnterpriseAccess();
            enterprise.Validate();
            LoadGrants(configuration.GetSection("Authentication:Entra:Resources"), enterprise.Resources);
            LoadGrants(configuration.GetSection("Authentication:Entra:WriteResources"), enterprise.WriteResources);
            services.AddSingleton(enterprise);
        }
        var authority = configuration["Authentication:Authority"] ?? DefaultAuthority;
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps
            || issuer.AbsolutePath != "/" || issuer.Query.Length != 0 || issuer.UserInfo.Length != 0 || issuer.Fragment.Length != 0)
            throw new InvalidOperationException("Authentication:Authority must be an absolute HTTPS root issuer URI.");
        var sessionOrigin = issuer;
        if (configuration["Authentication:SessionCheckOrigin"] is { } sessionAddress)
        {
            if (!Uri.TryCreate(sessionAddress, UriKind.Absolute, out var internalOrigin) || internalOrigin.Scheme != Uri.UriSchemeHttps
                || internalOrigin.AbsolutePath != "/" || internalOrigin.Query.Length != 0 || internalOrigin.UserInfo.Length != 0
                || internalOrigin.Fragment.Length != 0)
                throw new InvalidOperationException("Authentication:SessionCheckOrigin must be an HTTPS origin.");
            sessionOrigin = internalOrigin;
        }
        services.AddHttpClient(SessionClient, client => client.Timeout = TimeSpan.FromSeconds(5));
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            if (enterprise is not null)
            {
                enterprise.Configure(options);
                return;
            }
            options.IncludeErrorDetails = false;
            options.Authority = issuer.AbsoluteUri;
            options.Audience = configuration["Authentication:Audience"] ?? DefaultAudience;
            options.RequireHttpsMetadata = true;
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                ValidateIssuer = true, ValidIssuer = issuer.AbsoluteUri,
                ValidateAudience = true, ValidAudience = options.Audience,
                ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
                ValidateIssuerSigningKey = true, ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidTypes = ["at+jwt"], NameClaimType = "sub", RoleClaimType = "role", ClockSkew = TimeSpan.FromSeconds(30)
            };
            options.Events = new JwtBearerEvents();
            options.Events.OnTokenValidated = async context =>
            {
                // Independently validate JWTs here, then fail closed on revoked sessions or stale grants.
                var client = context.HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient(SessionClient);
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(sessionOrigin, "identity/sessions/validate"));
                request.Headers.Add(ManagedResourceScope.Header, "1");
                request.Headers.Authorization = AuthenticationHeaderValue.Parse(context.Request.Headers.Authorization.ToString());
                try
                {
                    using var response = await client.SendAsync(request, context.HttpContext.RequestAborted);
                    if (!response.IsSuccessStatusCode) context.Fail("The identity session is no longer valid.");
                    else if (response.Headers.TryGetValues(ManagedResourceScope.Header, out var versions))
                    {
                        if (response.StatusCode != HttpStatusCode.OK || !versions.SequenceEqual(["1"], StringComparer.Ordinal))
                        {
                            context.Fail("The identity resource scope is unavailable.");
                            return;
                        }
                        var scope = await response.Content.ReadFromJsonAsync<ManagedResourceScope>(context.HttpContext.RequestAborted);
                        if (scope?.Grants is null) context.Fail("The identity resource scope is unavailable.");
                        else context.HttpContext.Features.Set(scope);
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
                {
                    context.Fail("Identity session verification is unavailable.");
                }
            };
        });
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        var authorization = services.AddAuthorizationBuilder();
        authorization.AddPolicy(EnterpriseAccess.ServicePolicy, policy => policy.RequireAuthenticatedUser()
            .RequireClaim(EnterpriseAccess.VerifiedIdentity, "service").RequireClaim("banksphere.app_role", "AIServiceIdentity"));
        AddReferencePolicy(FraudReferencePolicy, "fraud-reviewer");
        AddReferencePolicy(CreditReferencePolicy, "credit-officer");
        foreach (var permission in BankingPermissions.All)
        {
            authorization.AddPolicy(permission, policy => policy.RequireAuthenticatedUser().RequireRole(permission)
                .AddRequirements(new PermissionRequirement(permission))
                .RequireAssertion(context => context.User.FindAll("scope").Any(claim => claim.Value.Split(' ').Contains(BankingPermissions.Scope, StringComparer.Ordinal))));
            authorization.AddPolicy("permission:" + permission, policy => policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission)));
        }
        return services;

        void AddReferencePolicy(string name, string specialist) =>
            authorization.AddPolicy(name, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
                (HasRolePermission(context.User, specialist) || HasRolePermission(context.User, "banking-operator"))
                && context.User.FindAll("scope").Any(claim => claim.Value.Split(' ').Contains(BankingPermissions.Scope, StringComparer.Ordinal))));

        static bool HasRolePermission(ClaimsPrincipal user, string permission) =>
            user.IsInRole(permission) && user.HasClaim(BankingPermissions.Claim, permission);
    }

    private static void LoadGrants(IConfiguration section, Dictionary<Guid, EnterpriseResourceGrant> grants)
    {
        foreach (var entry in section.GetChildren())
        {
            if (!Guid.TryParse(entry.Key, out var subject) || subject == Guid.Empty
                || entry.Get<EnterpriseResourceGrant>() is not { } grant)
                throw new InvalidOperationException("Invalid Entra resource grant.");
            grants[subject] = grant;
        }
    }

    public static RequestActor BankingActor(this ClaimsPrincipal user) => new(
        user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
        user.FindAll("role").Concat(user.FindAll(ClaimTypes.Role)).Select(claim => claim.Value).ToHashSet(StringComparer.Ordinal));
}
