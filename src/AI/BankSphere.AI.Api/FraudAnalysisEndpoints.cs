using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using BankSphere.AI.Infrastructure;
using BankSphere.Security;

namespace BankSphere.AI.Api;

internal static class FraudAnalysisEndpoints
{
    internal static void AddFraudEvidenceClients(this WebApplicationBuilder builder)
    {
        Add(FraudReadGateway.TransactionsClient, "Transactions", "http://banksphere-transactions-api");
        Add(FraudReadGateway.CustomersClient, "Customers", "http://banksphere-customers-api");
        Add(FraudReadGateway.CasesClient, "FraudInvestigation", "http://banksphere-fraudinvestigation-api");

        void Add(string name, string service, string fallback)
        {
            builder.Services.AddHttpClient(name, client =>
                {
                    client.BaseAddress = new Uri(builder.Configuration[$"Services:{service}"] ?? fallback);
                    client.Timeout = TimeSpan.FromSeconds(5);
                })
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
                .AddHttpMessageHandler<BearerForwardingHandler>();
        }
    }

    internal static void MapFraudAnalysis(this WebApplication app)
    {
        var cases = app.MapGroup("/api/fraud-cases/{id:guid}").RequireAuthorization("banking-reader", "fraud-reviewer").RequireBankingResources();
        cases.MapPost("/analyze", (Guid id, FraudInvestigationService service, HttpContext context) =>
            ExecuteAsync(context, async token => await service.AnalyzeAsync(id, token)))
            .RequireBankingResource(BankingResource.FraudCases, write: true).Produces<FraudAnalysisResult>();
        cases.MapGet("/analysis", (Guid id, FraudInvestigationService service, HttpContext context) =>
            ExecuteAsync(context, token => service.GetAsync(id, token)))
            .RequireBankingResource(BankingResource.FraudCases).Produces<FraudAnalysisResult>();
    }

    private static async Task<IResult> ExecuteAsync(HttpContext http, Func<CancellationToken, Task<FraudAnalysisResult?>> run)
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await run(http.RequestAborted);
            return result is null ? Problem(http, 404, "fraud.analysis_not_found") : Results.Ok(result);
        }
        catch (FraudAnalysisException error)
        {
            var (status, code) = error.Failure switch
            {
                FraudAnalysisFailure.Forbidden => (403, "fraud.evidence_forbidden"),
                FraudAnalysisFailure.Missing => (404, "fraud.source_not_found"),
                FraudAnalysisFailure.InvalidSource => (502, "fraud.invalid_source"),
                FraudAnalysisFailure.InvalidOutput => (502, "fraud.invalid_analysis"),
                FraudAnalysisFailure.Stale => (409, "fraud.analysis_stale"),
                FraudAnalysisFailure.StorageUnavailable => (503, "fraud.storage_unavailable"),
                _ => (503, "fraud.source_unavailable")
            };
            return Problem(http, status, code);
        }
        catch (ChatFailureException error)
        {
            return ChatEndpoints.Problem(error.Failure, http);
        }
    }

    private static IResult Problem(HttpContext http, int status, string code) => Results.Problem(statusCode: status, title: code,
        extensions: new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = http.TraceIdentifier });
}
