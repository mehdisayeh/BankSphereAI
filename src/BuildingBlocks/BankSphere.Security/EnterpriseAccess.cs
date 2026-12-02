using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace BankSphere.Security;

public sealed class EnterpriseAccess
{
    public const string VerifiedIdentity = "banksphere.identity";
    public const string ServicePolicy = "enterprise-ai-service";
    public Guid TenantId { get; set; }
    public Guid Audience { get; set; }
    public string DelegatedScope { get; set; } = "Banking.Access";
    public Guid[] UserClients { get; set; } = [];
    public Guid[] ServiceClients { get; set; } = [];
    public Dictionary<Guid, EnterpriseResourceGrant> Resources { get; set; } = [];
    public Dictionary<Guid, EnterpriseResourceGrant> WriteResources { get; set; } = [];
    public string Issuer => $"https://login.microsoftonline.com/{TenantId:D}/v2.0";

    public void Validate()
    {
        if (TenantId == Guid.Empty || Audience == Guid.Empty || UserClients.Length == 0
            || UserClients.Intersect(ServiceClients).Any() || string.IsNullOrWhiteSpace(DelegatedScope)
            || DelegatedScope.Any(char.IsWhiteSpace) || UserClients.Contains(Guid.Empty) || ServiceClients.Contains(Guid.Empty))
            throw new InvalidOperationException("Invalid Microsoft Entra banking identity configuration.");
    }

    internal void Configure(JwtBearerOptions options)
    {
        options.Authority = Issuer;
        options.Audience = Audience.ToString("D");
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = Issuer, ValidAudience = options.Audience, ValidateIssuer = true, ValidateAudience = true,
            IgnoreTrailingSlashWhenValidatingAudience = false, ValidateLifetime = true, RequireExpirationTime = true,
            RequireSignedTokens = true, ValidateIssuerSigningKey = true, ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = ["JWT", "at+jwt"], NameClaimType = "sub", RoleClaimType = "role", ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (context.Principal is { } principal && Normalize(principal) is { } verified)
                    context.Principal = verified;
                else
                    context.Fail("The banking identity or client is unauthorized.");
                return Task.CompletedTask;
            }
        };
    }

    internal ClaimsPrincipal? Normalize(ClaimsPrincipal principal)
    {
        if (principal.FindFirstValue("ver") != "2.0" || !Guid.TryParse(principal.FindFirstValue("tid"), out var tenant) || tenant != TenantId
            || !Guid.TryParse(principal.FindFirstValue("oid"), out var subject) || subject == Guid.Empty
            || !Guid.TryParse(principal.FindFirstValue("azp"), out var client))
            return null;
        var roles = principal.FindAll("roles").Select(item => item.Value).ToHashSet(StringComparer.Ordinal);
        var scopes = principal.FindFirstValue("scp")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var app = principal.FindFirstValue("idtyp") == "app";
        if (app ? scopes.Length != 0 || !ServiceClients.Contains(client) || !roles.SetEquals(["AIServiceIdentity"])
            : !UserClients.Contains(client) || !scopes.Contains(DelegatedScope, StringComparer.Ordinal) || roles.Contains("AIServiceIdentity"))
            return null;
        var claims = new List<Claim> { new("sub", subject.ToString("D")), new("tid", tenant.ToString("D")),
            new("azp", client.ToString("D")), new(VerifiedIdentity, app ? "service" : "human") };
        foreach (var role in roles.Where(role => Permissions.ContainsKey(role)))
        {
            claims.Add(new Claim("banksphere.app_role", role));
            foreach (var permission in Permissions[role])
            {
                claims.Add(new Claim("role", permission));
                claims.Add(new Claim(BankingPermissions.Claim, permission));
            }
        }
        if (!app)
            claims.Add(new Claim("scope", BankingPermissions.Scope));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, JwtBearerDefaults.AuthenticationScheme, "sub", "role"));
    }

    private static readonly Dictionary<string, string[]> Permissions = new(StringComparer.Ordinal)
    {
        ["BankingCustomer"] = ["banking-reader"],
        ["BankingAdvisor"] = ["banking-reader", "banking-operator"],
        ["FraudInvestigator"] = ["banking-reader", "fraud-reviewer"],
        ["ComplianceOfficer"] = ["banking-reader", "compliance-officer"],
        ["CreditAnalyst"] = ["banking-reader", "credit-officer"],
        ["Administrator"] = [],
        ["AIServiceIdentity"] = []
    };

    public static bool IsHuman(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true
        && (user.FindFirstValue(VerifiedIdentity) is { } identity ? identity == "human"
            : !string.IsNullOrWhiteSpace(user.FindFirstValue("sid")));

    public bool Allows(HttpContext context)
    {
        if (context.User.FindFirstValue(VerifiedIdentity) != "human"
            || context.User.FindFirstValue("tid") != TenantId.ToString("D")
            || !Guid.TryParse(context.User.FindFirstValue("sub"), out var subject))
            return false;

        // New routes with caller-supplied resources are denied until their ownership rule is defined.
        var raw = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var route = raw is null ? null : "/" + raw.Trim('/');
        var read = HttpMethods.IsGet(context.Request.Method);
        if (route is "/reference-data/customers" or "/reference-data/accounts" or "/reference-data/transactions")
            return read && context.User.IsInRole("banking-reader");
        if (route == "/reference-data/fraudinvestigation")
            return read && (context.User.IsInRole("fraud-reviewer") || context.User.IsInRole("banking-operator"));
        if (route == "/reference-data/creditassessment")
            return read && (context.User.IsInRole("credit-officer") || context.User.IsInRole("banking-operator"));
        if (route == "/reference-data/compliance")
            return read && context.User.IsInRole("compliance-officer");
        if (route is "/operations/dashboard/customers" or "/operations/dashboard/accounts" or "/operations/dashboard/transactions")
            return read && context.User.IsInRole("banking-reader");
        if (route is "/operations/dashboard/fraud" or "/operations/dashboard/monitoring" or "/monitoring/alerts"
            or "/monitoring/alerts/{id:guid}")
            return read && context.User.IsInRole("fraud-reviewer");
        if (route == "/operations/dashboard/credit")
            return read && context.User.IsInRole("credit-officer");
        if (route == "/operations/dashboard/compliance")
            return read && context.User.IsInRole("compliance-officer");
        if (route == "/api/ai/workflow-executions")
            return read && context.User.IsInRole("fraud-reviewer");
        if (route == "/operations/dashboard/ai")
            return read && Staff(context.User);
        if (route is "/compliance-cases")
            return read && context.User.IsInRole("compliance-officer");
        if (route is "/credit-applications")
            return read && context.User.IsInRole("credit-officer");
        if (route is "/investigations")
            return read && context.User.IsInRole("fraud-reviewer");
        if (route is "/customers" or "/accounts" or "/transactions")
            return read; // The owning service independently restricts its directory to the verified subject's resource IDs.
        if (route == "/api/ai/copilot/stream")
            return HttpMethods.IsPost(context.Request.Method) && context.User.IsInRole("banking-reader");
        if (route is "/api/ai/chat" or "/api/ai/chat/stream" or "/api/ai/sessions" or "/api/ai/sessions/{id:guid}"
            or "/api/ai/sessions/{id:guid}/chat")
            return true; // Session repository enforces ownership before retrieving history.
        if (route is "/api/knowledge/search" or "/api/knowledge/ask" or "/api/knowledge/documents"
            or "/api/knowledge/documents/{id:guid}/status")
            return Staff(context.User);
        if (route == "/api/knowledge/documents/{id:guid}")
            return read ? Staff(context.User) : HttpMethods.IsDelete(context.Request.Method) && context.User.IsInRole("compliance-officer");
        if (route is "/api/knowledge/documents/{id:guid}/lifecycle" or "/api/knowledge/documents/{id:guid}/metadata")
            return HttpMethods.IsPatch(context.Request.Method) && context.User.IsInRole("compliance-officer");
        if (route == "/api/knowledge/documents/{id:guid}/reindex")
            return HttpMethods.IsPost(context.Request.Method) && context.User.IsInRole("compliance-officer");
        if (route is "/mcp" or "/a2a" or "/api/approvals/pending" or "/api/approvals/{id:guid}"
            or "/api/approvals/{id:guid}/approve" or "/api/approvals/{id:guid}/reject" or "/api/approvals/{id:guid}/request-evidence")
            return Staff(context.User); // Protocol/task/approval handlers independently resolve scoped IDs.

        if (context.GetEndpoint()?.Metadata.GetMetadata<OperationalWrite>() is not null)
            return HttpMethods.IsPost(context.Request.Method) && WriteResources.ContainsKey(subject);

        if (!Resources.TryGetValue(subject, out var grant))
            return false;
        var key = route switch
        {
            "/transactions/{transactionId:guid}/investigations" => "transactionId",
            "/accounts/{accountId:guid}/transactions" => "accountId",
            "/customers/{customerId:guid}/accounts" or "/customers/{customerId:guid}/transactions"
                or "/customers/{customerId:guid}/credit-applications" or "/customers/{customerId:guid}/compliance-cases" => "customerId",
            _ => "id"
        };
        if (!Guid.TryParse(context.Request.RouteValues[key]?.ToString(), out var id) || id == Guid.Empty)
            return false;
        return route switch
        {
            "/customers/{id:guid}" or "/customers/{id:guid}/eligibility" => read && grant.Customers.Contains(id),
            "/customers/{customerId:guid}/accounts" or "/customers/{customerId:guid}/transactions" => read && grant.Customers.Contains(id),
            "/customers/{id:guid}/fraud-risk" => read && Staff(context.User) && grant.Customers.Contains(id),
            "/customers/{id:guid}/contact" => HttpMethods.IsPut(context.Request.Method) && grant.Customers.Contains(id),
            "/accounts/{id:guid}" or "/accounts/{id:guid}/balance" or "/accounts/{id:guid}/lifecycle-history" or "/accounts/{accountId:guid}/transactions" => read && grant.Accounts.Contains(id),
            "/transactions/{id:guid}" or "/transactions/{id:guid}/fraud-history" => read && grant.Transactions.Contains(id),
            "/transactions/{transactionId:guid}/investigations" => read && context.User.IsInRole("fraud-reviewer") && grant.Transactions.Contains(id),
            "/investigations/{id:guid}" or "/investigations/{id:guid}/analysis-evidence"
                or "/investigations/{id:guid}/timeline" or "/investigations/{id:guid}/mcp-evidence" or "/investigations/{id:guid}/analysis-status"
                => read && context.User.IsInRole("fraud-reviewer") && grant.FraudCases.Contains(id),
            "/api/investigations/{id:guid}/status" or "/api/investigations/{id:guid}/report"
                or "/api/investigations/{id:guid}/executions" or "/api/investigations/{id:guid}/executions/{executionId:guid}"
                or "/api/investigations/{id:guid}/executions/{executionId:guid}/events"
                or "/api/fraud-cases/{id:guid}/analysis" => read && context.User.IsInRole("fraud-reviewer") && grant.FraudCases.Contains(id),
            "/api/investigations/{id:guid}/start" or "/api/investigations/{id:guid}/decision" or "/api/fraud-cases/{id:guid}/analyze"
                => HttpMethods.IsPost(context.Request.Method) && context.User.IsInRole("fraud-reviewer") && grant.FraudCases.Contains(id),
            "/customers/{customerId:guid}/compliance-cases" => read && context.User.IsInRole("compliance-officer") && grant.Customers.Contains(id),
            "/compliance-cases/{id:guid}" => read && context.User.IsInRole("compliance-officer") && grant.ComplianceCases.Contains(id),
            "/customers/{customerId:guid}/credit-applications" => read && context.User.IsInRole("credit-officer") && grant.Customers.Contains(id),
            "/credit-applications/{id:guid}" or "/credit-applications/{id:guid}/status" or "/credit-applications/{id:guid}/mcp-summary"
                => read && context.User.IsInRole("credit-officer") && grant.CreditApplications.Contains(id),
            _ => false
        };
    }

    private static bool Staff(ClaimsPrincipal user) =>
        user.IsInRole("fraud-reviewer") || user.IsInRole("compliance-officer") || user.IsInRole("credit-officer");
}

public sealed class EnterpriseResourceGrant
{
    public Guid[] Customers { get; set; } = [];
    public Guid[] Accounts { get; set; } = [];
    public Guid[] Transactions { get; set; } = [];
    public Guid[] FraudHistories { get; set; } = [];
    public Guid[] FraudCases { get; set; } = [];
    public Guid[] ComplianceCases { get; set; } = [];
    public Guid[] CreditApplications { get; set; } = [];
}
