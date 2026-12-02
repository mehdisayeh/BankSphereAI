using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using BankSphere.Observability;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Yarp.ReverseProxy;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Model;
using Yarp.ReverseProxy.Transforms;

namespace BankSphere.Gateway;

internal static class GatewayExtensions
{
    private const string CorrelationHeader = "X-Correlation-ID";
    private const string CorsPolicy = "banking-frontend";

    internal static void AddBankSphereGateway(this WebApplicationBuilder builder)
    {
        builder.AddServiceDefaults();
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        builder.Logging.AddFilter("Yarp.ReverseProxy.Forwarder", LogLevel.Warning);
        builder.Services.AddBankingSecurity(builder.Configuration);
        builder.Services.AddProblemDetails();
        builder.Services.AddRequestTimeouts();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("gateway-investigator", Combine(options, "banking-reader", "fraud-reviewer"));
            options.AddPolicy("gateway-policy-ingestion", Combine(options, "banking-reader", "compliance-officer"));
        });
        ConfigureSecurity(builder);
        ConfigureRateLimits(builder);

        var clusters = GatewayRoutes.Clusters(builder.Configuration);
        var routes = GatewayRoutes.Build(builder);
        builder.Services.AddReverseProxy()
            .LoadFromMemory(routes, clusters)
            .AddServiceDiscoveryDestinationResolver()
            .AddTransforms(transform =>
            {
                transform.AddRequestTransform(context =>
                {
                    context.ProxyRequest.Headers.TryAddWithoutValidation(CorrelationHeader, context.HttpContext.TraceIdentifier);
                    context.ProxyRequest.Headers.Remove(ManagedResourceScope.Header);
                    if (transform.Route.ClusterId != "identity")
                        context.ProxyRequest.Headers.Remove("Cookie");
                    return ValueTask.CompletedTask;
                });
                transform.AddResponseTransform(context =>
                {
                    if (context.ProxyResponse is not null &&
                        context.HttpContext.Features.Get<IStatusCodePagesFeature>() is { } pages)
                        pages.Enabled = false;
                    return ValueTask.CompletedTask;
                });
            });

        builder.Services.AddHealthChecks().AddCheck<DestinationReadiness>("destinations", tags: ["ready"]);
    }

    internal static void UseBankSphereGateway(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.Use(async (context, next) =>
        {
            var supplied = context.Request.Headers[CorrelationHeader].ToString();
            context.TraceIdentifier = Guid.TryParse(supplied, out var id) ? id.ToString("D") : Guid.NewGuid().ToString("D");
            context.Request.Headers.Remove(CorrelationHeader);
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[CorrelationHeader] = context.TraceIdentifier;
                return Task.CompletedTask;
            });
            foreach (var header in context.Request.Headers.Keys.ToArray())
            {
                if (header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
                    header.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase) ||
                    header.StartsWith("X-User-", StringComparison.OrdinalIgnoreCase) ||
                    header.StartsWith("X-Auth-", StringComparison.OrdinalIgnoreCase) ||
                    header.Equals("Forwarded", StringComparison.OrdinalIgnoreCase) ||
                    header.Equals("X-Banking-Delegation", StringComparison.OrdinalIgnoreCase) ||
                    header.Equals("X-Real-IP", StringComparison.OrdinalIgnoreCase))
                    context.Request.Headers.Remove(header);
            }
            await next(context);
        });
        app.UseExceptionHandler(error => error.Run(context => WriteProblem(context,
            context.Features.Get<IExceptionHandlerFeature>()?.Error is BadHttpRequestException badRequest
                ? badRequest.StatusCode : StatusCodes.Status500InternalServerError)));
        app.UseStatusCodePages(status => WriteProblem(status.HttpContext, status.HttpContext.Response.StatusCode));
        if (!app.Environment.IsDevelopment())
            app.UseHsts();
        app.Use(async (context, next) =>
        {
            if (!context.Request.IsHttps &&
                context.Request.Path != "/health/live" && context.Request.Path != "/health/ready")
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (context.Request.Headers.ContainsKey("Upgrade") || HttpMethods.IsConnect(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next(context);
        });
        app.UseRouting();
        app.UseCors(CorsPolicy);
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.UseRequestTimeouts();
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<RouteModel>()?.Config.MaxRequestBodySize is long limit &&
                context.Request.ContentLength > limit)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            await next(context);
            if (!context.Response.HasStarted && context.Features.Get<IForwarderErrorFeature>() is not null &&
                context.Features.Get<IStatusCodePagesFeature>() is { } pages)
                pages.Enabled = true;
        });
        app.MapBankSphereHealthChecks();
        if (app.Configuration["Gateway:WorkspaceDirectory"] is { Length: > 0 } workspace)
            app.MapWorkspace(workspace);
        else if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Gateway:EnableBrowserAuthHarness"))
            app.MapBrowserAuthHarness();
        if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Gateway:EnableApiDescriptions"))
        {
            app.MapGet("/openapi", (IProxyConfigProvider provider) => provider.GetConfig().Routes.Select(route => new
            {
                service = route.ClusterId,
                path = route.Match.Path,
                methods = route.Match.Methods,
                authorization = route.AuthorizationPolicy
            })).RequireAuthorization("banking-reader").RequireRateLimiting("banking");
        }
        app.MapReverseProxy();
    }

    private static Task WriteProblem(HttpContext context, int status) =>
        Results.Problem(statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["correlationId"] = context.TraceIdentifier
        }).ExecuteAsync(context);

    private static AuthorizationPolicy Combine(AuthorizationOptions options, string first, string second) =>
        AuthorizationPolicy.Combine(options.GetPolicy(first)!, options.GetPolicy(second)!);

    private static void ConfigureSecurity(WebApplicationBuilder builder)
    {
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownNetworks.Clear();
            var proxies = builder.Configuration.GetSection("Gateway:TrustedProxies").Get<string[]>() ?? [];
            if (proxies.Length == 0)
            {
                options.ForwardedHeaders = ForwardedHeaders.None;
                return;
            }
            foreach (var proxy in proxies)
                options.KnownProxies.Add(IPAddress.Parse(proxy));
        });

        builder.Services.AddCors(options =>
        {
            var origins = builder.Configuration.GetSection("Gateway:Cors:Origins").Get<string[]>() ?? [];
            foreach (var origin in origins)
                if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https"
                    || uri.GetLeftPart(UriPartial.Authority) != origin || uri.UserInfo.Length != 0 || uri.Host.Contains('*'))
                    throw new InvalidOperationException("Gateway CORS origins must be exact HTTPS origins.");

            options.AddPolicy(CorsPolicy, policy => policy
                .WithOrigins(origins)
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                .WithHeaders("Authorization", "Content-Type", "X-CSRF-TOKEN", "Idempotency-Key", "Idempotency-Reconcile", "Last-Event-ID", CorrelationHeader)
                .WithExposedHeaders(CorrelationHeader, "Retry-After", "Location", "WWW-Authenticate", "Idempotency-Replayed")
                .AllowCredentials());
        });
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65536);
    }

    private static void ConfigureRateLimits(WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            Add("authentication", 30);
            Add("banking", 120);
            Add("writes", 30);
            Add("ai", 20);

            void Add(string name, int defaultLimit)
            {
                var limit = builder.Configuration.GetValue($"Gateway:RateLimits:{name}:PermitLimit", defaultLimit);
                var window = builder.Configuration.GetValue($"Gateway:RateLimits:{name}:WindowSeconds", 60);
                if (limit <= 0 || window <= 0)
                    throw new InvalidOperationException($"Invalid rate limit for {name}.");
                options.AddPolicy(name, context =>
                {
                    var subject = context.User.Identity?.IsAuthenticated == true ? context.User.BankingActor().Subject : null;
                    var partition = name != "authentication" && !string.IsNullOrEmpty(subject)
                        ? $"user:{subject}" : $"ip:{context.Connection.RemoteIpAddress}";
                    return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit, Window = TimeSpan.FromSeconds(window), QueueLimit = 0
                    });
                });
            }
        });
    }

    private sealed class DestinationReadiness(IProxyStateLookup proxy) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            foreach (var service in GatewayRoutes.Services)
                if (!proxy.TryGetCluster(service, out var cluster) ||
                    !cluster.DestinationsState.AvailableDestinations.Any(destination =>
                        destination.Health.Active == DestinationHealth.Healthy))
                    return Task.FromResult(HealthCheckResult.Unhealthy());
            return Task.FromResult(HealthCheckResult.Healthy());
        }
    }
}
