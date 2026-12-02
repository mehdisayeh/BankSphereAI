using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BankSphere.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;
using Yarp.ReverseProxy.Forwarder;

namespace BankSphere.Gateway.IntegrationTests;

public sealed class GatewayFixture : IAsyncLifetime
{
    private const string Issuer = "https://issuer.test/";
    private readonly RSA signingKey = RSA.Create(2048);
    private readonly RSA tlsKey = RSA.Create(2048);
    private X509Certificate2? certificate;
    private WebApplication? downstream;
    private WebApplicationFactory<Program>? gateway;
    private readonly TaskCompletionSource streamCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource workflowStreamCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task WorkflowStreamCancelled => workflowStreamCancelled.Task;
    private readonly TaskCompletionSource copilotStreamCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task CopilotStreamCancelled => copilotStreamCancelled.Task;
    internal Task StreamCancelled => streamCancelled.Task;

    public async Task InitializeAsync()
    {
        var request = new CertificateRequest("CN=localhost", tlsKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
        {
            foreach (var service in Services)
            {
                options.Listen(IPAddress.Loopback, 0, endpoint =>
                {
                    if (service == "identity")
                        endpoint.UseHttps(certificate);
                });
            }
        });
        downstream = builder.Build();
        downstream.MapGet("/health/ready", () => Results.Ok());
        downstream.MapPost("/api/ai/chat/stream", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            try
            {
                await context.Response.WriteAsync("event: delta\ndata: first\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                streamCancelled.TrySetResult();
            }
        });
        downstream.MapPost("/api/ai/copilot/stream", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            try
            {
                await context.Response.WriteAsync("event: status\ndata: checking_evidence\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                copilotStreamCancelled.TrySetResult();
            }
        });
        downstream.MapGet("/api/investigations/{id:guid}/executions/{executionId:guid}/events", async (HttpContext context) =>
        {
            context.Response.ContentType = "text/event-stream";
            try
            {
                var cursor = context.Request.Headers["Last-Event-ID"].ToString();
                await context.Response.WriteAsync($"id: 21\nevent: stage.started\ndata: {cursor}\n\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
                await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                workflowStreamCancelled.TrySetResult();
            }
        });
        downstream.MapGet("/identity/me", () => Results.StatusCode(404));
        downstream.MapPost("/customers", () => Results.Problem(statusCode: 409, title: "customer.duplicate"));
        downstream.MapFallback("/{**path}", async context =>
        {
            using var body = new StreamReader(context.Request.Body);
            await context.Response.WriteAsJsonAsync(new
            {
                port = context.Connection.LocalPort,
                path = context.Request.Path.Value,
                method = context.Request.Method,
                query = context.Request.QueryString.ToString(),
                body = await body.ReadToEndAsync(context.RequestAborted),
                correlation = context.Request.Headers["X-Correlation-ID"].ToString(),
                traceparent = context.Request.Headers["traceparent"].ToString(),
                forwarded = context.Request.Headers["X-Forwarded-For"].ToString(),
                spoofed = context.Request.Headers.ContainsKey("X-User-Id") || context.Request.Headers.ContainsKey("Forwarded")
                    || context.Request.Headers.ContainsKey("X-Banking-Delegation"),
                bearer = context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.Ordinal)
            }, context.RequestAborted);
        });
        await downstream.StartAsync();
        var addresses = downstream.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses
            .Select(address => new Uri(address)).ToArray();
        var settings = new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = Issuer,
            ["Gateway:EnableApiDescriptions"] = "true",
            ["Gateway:Cors:Origins:0"] = "https://frontend.test",
            ["Gateway:RateLimits:authentication:PermitLimit"] = "2"
        };
        var httpAddresses = new Queue<Uri>(addresses.Where(address => address.Scheme == "http"));
        var ports = new Dictionary<string, int>();
        foreach (var service in Services)
        {
            var address = service == "identity" ? addresses.Single(uri => uri.Scheme == "https") : httpAddresses.Dequeue();
            var port = address.Port;
            ports[service] = port;
            settings[$"Services:banksphere-{service}-api:{address.Scheme}:0"] = address.AbsoluteUri;
        }
        Ports = ports;
        gateway = MakeGateway(settings);
        UnavailableSettings = new(settings) { ["Services:banksphere-ai-api:http:0"] = "http://127.0.0.1:1/" };
    }

    private static readonly string[] Services =
        ["identity", "customers", "accounts", "transactions", "fraudinvestigation", "compliance", "creditassessment", "ai"];

    internal IReadOnlyDictionary<string, int> Ports { get; private set; } = new Dictionary<string, int>();
    private Dictionary<string, string?> UnavailableSettings { get; set; } = [];

    internal HttpClient Client() => gateway!.CreateClient(new() { BaseAddress = new("https://gateway.test"), AllowAutoRedirect = false, HandleCookies = false });

    internal WebApplicationFactory<Program> WorkspaceGateway(string directory) =>
        gateway!.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(configuration =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Gateway:WorkspaceDirectory"] = directory })));

    internal WebApplicationFactory<Program> UnavailableGateway() => MakeGateway(UnavailableSettings);

    internal string Token(string role, bool expired = false, string issuer = Issuer, string audience = "banksphere", RSA? key = null, string? additionalRole = null)
    {
        var now = DateTime.UtcNow.AddMinutes(expired ? -30 : 0);
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString("D")), new("scope", "banking"), new("role", role), new("permission", role)
        };
        if (additionalRole is not null)
        {
            claims.Add(new("role", additionalRole));
            claims.Add(new("permission", additionalRole));
        }
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims), Issuer = issuer, Audience = audience, TokenType = "at+jwt",
            NotBefore = now.AddMinutes(-1), IssuedAt = now, Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(key ?? signingKey), SecurityAlgorithms.RsaSha256)
        });
    }

    private WebApplicationFactory<Program> MakeGateway(Dictionary<string, string?> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(settings));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IForwarderHttpClientFactory>(new TestForwarderFactory(certificate!.GetCertHashString()));
                services.AddHttpClient(BankingSecurity.SessionClient).ConfigurePrimaryHttpMessageHandler(() => new SessionValidator());
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var metadata = new OpenIdConnectConfiguration { Issuer = Issuer };
                    metadata.SigningKeys.Add(new RsaSecurityKey(signingKey));
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                });
            });
        });

    public async Task DisposeAsync()
    {
        if (gateway is not null)
            await gateway.DisposeAsync();
        if (downstream is not null)
        {
            await downstream.StopAsync();
            await downstream.DisposeAsync();
        }
        certificate?.Dispose();
        signingKey.Dispose();
        tlsKey.Dispose();
    }

    private sealed class TestForwarderFactory(string thumbprint) : ForwarderHttpClientFactory
    {
        protected override void ConfigureHandler(ForwarderHttpClientContext context, SocketsHttpHandler handler)
        {
            base.ConfigureHandler(context, handler);
            handler.SslOptions.RemoteCertificateValidationCallback = (_, peer, _, _) => peer?.GetCertHashString() == thumbprint;
        }
    }

    private sealed class SessionValidator : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(request.RequestUri?.AbsolutePath == "/identity/sessions/validate"
                && request.Headers.Authorization?.Scheme == "Bearer" ? HttpStatusCode.NoContent : HttpStatusCode.Unauthorized));
    }
}


