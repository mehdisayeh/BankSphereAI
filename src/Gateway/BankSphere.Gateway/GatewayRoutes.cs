using BankSphere.Security;
﻿using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;

namespace BankSphere.Gateway;

internal static class GatewayRoutes
{
    internal static readonly string[] Services =
        ["identity", "customers", "accounts", "transactions", "fraudinvestigation", "compliance", "creditassessment", "ai"];

    internal static string Destination(IConfiguration configuration, string service)
    {
        var scheme = configuration[$"Gateway:DownstreamSchemes:{service}"] ?? (service == "identity" ? "https" : "http");
        if (scheme is not ("http" or "https") || (service == "identity" && scheme != "https"))
            throw new InvalidOperationException($"Invalid downstream scheme for {service}.");
        return $"{scheme}://banksphere-{service}-api";
    }

    internal static ClusterConfig[] Clusters(IConfiguration configuration) => Services.Select(service => new ClusterConfig
    {
        ClusterId = service,
        Destinations = new Dictionary<string, DestinationConfig>
        {
            ["discovery"] = new() { Address = Destination(configuration, service) }
        },
        HttpRequest = new ForwarderRequestConfig
        {
            ActivityTimeout = TimeSpan.FromSeconds(service == "ai" ? 120 : 30),
            AllowResponseBuffering = false
        },
        HealthCheck = new HealthCheckConfig
        {
            Active = new ActiveHealthCheckConfig
            {
                Enabled = true, Path = "/health/ready", Policy = "ConsecutiveFailures",
                Interval = TimeSpan.FromSeconds(15), Timeout = TimeSpan.FromSeconds(3)
            }
        }
    }).ToArray();

    internal static RouteConfig[] Build(WebApplicationBuilder builder)
    {
        const string reader = "banking-reader";
        const string writer = "banking-operator";
        const string reviewer = "fraud-reviewer";
        const string compliance = "compliance-officer";
        const string investigator = "gateway-investigator";
        const string ingestion = "gateway-policy-ingestion";

        var routes = new List<RouteConfig>();
        void Map(string service, string method, string path, string policy = "Default",
            string? rate = null, string? target = null, int timeoutSeconds = 30)
        {
            var key = rate ?? (method == "GET" ? "banking" : "writes");
            var maxBody = builder.Configuration.GetValue<long?>($"Gateway:BodyLimits:{(path == "/api/knowledge/documents" ? "knowledge-upload" : service)}") ??
                (path == "/api/knowledge/documents" ? 2162688 : service == "identity" ? 32768 : 65536);
            if (maxBody <= 0)
                throw new InvalidOperationException($"Invalid gateway body limit for {service}.");
            routes.Add(new RouteConfig
            {
                RouteId = $"{service}:{method}:{path}",
                ClusterId = service,
                Match = new RouteMatch { Path = path, Methods = [method] },
                AuthorizationPolicy = policy,
                RateLimiterPolicy = key,
                MaxRequestBodySize = maxBody,
                Timeout = TimeSpan.FromSeconds(timeoutSeconds),
                Transforms = target is null ? null : [new Dictionary<string, string> { ["PathSet"] = target }]
            });
        }

        foreach (var path in new[] { "/identity/antiforgery", "/connect/authorize" })
            Map("identity", "GET", path, "Anonymous", "authentication");
        foreach (var path in new[] { "/identity/register", "/identity/login", "/identity/confirm-email",
            "/identity/forgot-password", "/identity/reset-password", "/connect/token" })
            Map("identity", "POST", path, "Anonymous", "authentication");
        foreach (var path in new[] { "/identity/change-password", "/identity/revoke-sessions", "/identity/logout" })
            Map("identity", "POST", path, rate: "authentication");
        Map("identity", "GET", "/identity/me");
        Map("identity", "GET", "/identity/sessions/validate");
        if ((builder.Configuration["Authentication:Mode"] ?? "BankSphere") == "BankSphere")
        {
            const string admin = "/identity/administration";
            foreach (var path in new[] { "/capabilities", "/users", "/users/{id:guid}", "/roles", "/users/{id:guid}/sessions", "/audit", "/resource-catalog", "/users/{id:guid}/grants", "/users/{id:guid}/grant-history" })
                Map("identity", "GET", admin + path);
            foreach (var path in new[] { "/users/{id:guid}/enabled", "/users/{id:guid}/lockout", "/users/{id:guid}/roles/{role:length(1,64)}" })
                Map("identity", "PUT", admin + path);
            Map("identity", "DELETE", admin + "/users/{id:guid}/roles/{role:length(1,64)}");
            Map("identity", "DELETE", admin + "/users/{id:guid}/sessions/{session:length(1,100)}");
            foreach (var method in new[] { "PUT", "DELETE" })
                Map("identity", method, admin + "/users/{id:guid}/grants/{resource}/{resourceId:guid}/{mode}");
        }
        foreach (var path in new[] { "/.well-known/openid-configuration", "/.well-known/jwks" })
            Map("identity", "GET", path, "Anonymous");

        Map("customers", "GET", "/reference-data/customers", "banking-reader");
        Map("accounts", "GET", "/reference-data/accounts", "banking-reader");
        Map("transactions", "GET", "/reference-data/transactions", "banking-reader");
        Map("fraudinvestigation", "GET", "/reference-data/fraudinvestigation", BankingSecurity.FraudReferencePolicy);
        Map("creditassessment", "GET", "/reference-data/creditassessment", BankingSecurity.CreditReferencePolicy);
        Map("compliance", "GET", "/reference-data/compliance", "compliance-officer");

        Map("customers", "GET", "/operations/audit/customers", reader);
        Map("accounts", "GET", "/operations/audit/accounts", reader);
        Map("transactions", "GET", "/operations/audit/transactions", reader);
        Map("fraudinvestigation", "GET", "/operations/audit/fraud", reader);
        Map("creditassessment", "GET", "/operations/audit/credit", "credit-officer");
        Map("compliance", "GET", "/operations/audit/compliance", compliance);

        Map("customers", "GET", "/operations/dashboard/customers", reader);
        Map("accounts", "GET", "/operations/dashboard/accounts", reader);
        Map("transactions", "GET", "/operations/dashboard/transactions", reader);
        Map("fraudinvestigation", "GET", "/operations/dashboard/fraud", investigator);
        Map("creditassessment", "GET", "/operations/dashboard/credit", "credit-officer");
        Map("compliance", "GET", "/operations/dashboard/compliance", compliance);
        Map("transactions", "GET", "/operations/dashboard/monitoring", investigator);
        Map("ai", "GET", "/operations/dashboard/ai", investigator);
        Map("ai", "GET", "/operations/audit/ai-approvals", investigator);
        Map("transactions", "GET", "/monitoring/alerts", investigator);
        Map("transactions", "GET", "/monitoring/alerts/{id:guid}", investigator);

        Map("customers", "POST", "/customers", writer);
        Map("customers", "GET", "/customers", reader);
        Map("customers", "GET", "/customers/{id:guid}", reader);
        Map("customers", "GET", "/customers/{id:guid}/eligibility", reader);
        Map("customers", "PUT", "/customers/{id:guid}/contact", writer);
        Map("accounts", "POST", "/accounts", writer);
        Map("accounts", "GET", "/accounts", reader);
        Map("accounts", "GET", "/accounts/{id:guid}", reader);
        Map("accounts", "GET", "/accounts/{id:guid}/balance", reader);
        Map("accounts", "GET", "/accounts/{id:guid}/lifecycle-history", reader);
        foreach (var action in new[] { "activation", "suspension", "closure" })
            Map("accounts", "POST", $"/accounts/{{id:guid}}/{action}", writer);
        foreach (var action in new[] { "freeze", "unfreeze", "restrictions", "restriction-removal" })
            Map("accounts", "POST", $"/accounts/{{id:guid}}/{action}", compliance);
        Map("accounts", "GET", "/customers/{customerId:guid}/accounts", reader);
        Map("transactions", "GET", "/transactions", reader);
        Map("transactions", "GET", "/customers/{customerId:guid}/transactions", reader);
        Map("transactions", "GET", "/accounts/{accountId:guid}/transactions", reader);
        Map("transactions", "GET", "/transactions/{id:guid}", reader);
        Map("transactions", "POST", "/simulation/transactions", "simulator");
        Map("fraudinvestigation", "POST", "/investigations", writer);
        Map("fraudinvestigation", "GET", "/investigations", reader);
        Map("fraudinvestigation", "GET", "/transactions/{transactionId:guid}/investigations", reader);
        Map("fraudinvestigation", "GET", "/investigations/{id:guid}", reader);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/evidence", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/reviews", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/decisions", reviewer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/assignments", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/notes", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/escalation", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/resolution", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/closure", writer);
        Map("fraudinvestigation", "POST", "/investigations/{id:guid}/reopening", writer);
        Map("fraudinvestigation", "GET", "/investigations/{id:guid}/timeline", reader);
        Map("compliance", "POST", "/compliance-cases", compliance);
        Map("compliance", "GET", "/compliance-cases", compliance);
        Map("compliance", "GET", "/customers/{customerId:guid}/compliance-cases", compliance);
        Map("compliance", "GET", "/compliance-cases/{id:guid}", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/review-start", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/evidence-requests", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/screenings", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/kyc-reviews", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/due-diligence", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/documents", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/risk-assessments", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/decisions", compliance);
        Map("compliance", "POST", "/compliance-cases/{id:guid}/closure", compliance);
        Map("creditassessment", "POST", "/credit-applications", writer);
        Map("creditassessment", "GET", "/credit-applications", reader);
        Map("creditassessment", "GET", "/customers/{customerId:guid}/credit-applications", reader);
        Map("creditassessment", "GET", "/credit-applications/{id:guid}/status", reader);
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/assessment-start", "credit-officer");
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/document-requests", "credit-officer");
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/documents", writer);
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/resubmission", writer);
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/assessments", "credit-officer");
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/recommendations", "credit-officer");
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/reviews", "credit-officer");
        Map("creditassessment", "POST", "/credit-applications/{id:guid}/decisions", "credit-officer");
        Map("creditassessment", "GET", "/credit-applications/{id:guid}", "credit-officer");

        Map("ai", "GET", "/api/ai", "Anonymous", "ai", target: "/");
        Map("ai", "POST", "/api/ai/chat", reader, "ai", timeoutSeconds: 120);
        Map("ai", "POST", "/api/ai/copilot/stream", reader, "ai", timeoutSeconds: 120);
        Map("ai", "POST", "/api/ai/chat/stream", reader, "ai", timeoutSeconds: 600);
        Map("ai", "POST", "/api/ai/sessions", reader, "ai");
        Map("ai", "GET", "/api/ai/sessions", reader, "ai");
        Map("ai", "GET", "/api/ai/sessions/{id:guid}", reader, "ai");
        Map("ai", "PATCH", "/api/ai/sessions/{id:guid}", reader, "writes");
        Map("ai", "DELETE", "/api/ai/sessions/{id:guid}", reader, "writes");
        Map("ai", "GET", "/api/ai/workflow-executions", investigator, "ai");
        Map("ai", "GET", "/api/investigations/{id:guid}/executions/{executionId:guid}", investigator, "ai");
        Map("ai", "GET", "/api/investigations/{id:guid}/executions/{executionId:guid}/events", investigator, "ai", timeoutSeconds: 65);
        Map("ai", "POST", "/api/ai/sessions/{id:guid}/chat", reader, "ai", timeoutSeconds: 120);
        Map("ai", "POST", "/api/fraud-cases/{id:guid}/analyze", investigator, "ai", timeoutSeconds: 120);
        Map("ai", "GET", "/api/fraud-cases/{id:guid}/analysis", investigator, "ai");
        foreach (var suffix in new[] { "start", "decision" })
            Map("ai", "POST", $"/api/investigations/{{id:guid}}/{suffix}", investigator, "writes", timeoutSeconds: 120);
        foreach (var suffix in new[] { "status", "report", "executions" })
            Map("ai", "GET", $"/api/investigations/{{id:guid}}/{suffix}", investigator, "ai");
        Map("ai", "GET", "/api/approvals/pending", investigator, "ai");
        Map("ai", "GET", "/api/approvals/{id:guid}", investigator, "ai");
        foreach (var suffix in new[] { "approve", "reject", "request-evidence" })
            Map("ai", "POST", $"/api/approvals/{{id:guid}}/{suffix}", investigator, "writes");
        Map("ai", "POST", "/api/knowledge/documents", ingestion, "writes", timeoutSeconds: 120);
        Map("ai", "GET", "/api/knowledge/documents", reader, "ai");
        Map("ai", "GET", "/api/knowledge/audit", ingestion, "ai");
        Map("ai", "GET", "/api/knowledge/documents/{id:guid}", reader, "ai");
        Map("ai", "PATCH", "/api/knowledge/documents/{id:guid}/metadata", ingestion, "writes", timeoutSeconds: 120);
        Map("ai", "PATCH", "/api/knowledge/documents/{id:guid}/lifecycle", ingestion, "writes");
        Map("ai", "POST", "/api/knowledge/documents/{id:guid}/reindex", ingestion, "writes", timeoutSeconds: 120);
        Map("ai", "DELETE", "/api/knowledge/documents/{id:guid}", ingestion, "writes", timeoutSeconds: 120);
        Map("ai", "GET", "/api/knowledge/documents/{id:guid}/status", reader, "ai");
        Map("ai", "POST", "/api/knowledge/search", reader, "ai", timeoutSeconds: 120);
        Map("ai", "POST", "/api/knowledge/ask", reader, "ai", timeoutSeconds: 120);

        if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Gateway:EnableApiDescriptions"))
            foreach (var service in Services)
                Map(service, "GET", $"/openapi/{service}.json", reader, target: "/swagger/v1/swagger.json");
        return [.. routes];
    }
}
