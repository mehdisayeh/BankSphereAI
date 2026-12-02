using System.Security.Claims;
using BankSphere.ServiceDefaults;
using System.Globalization;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using BankSphere.AI.Infrastructure;
using BankSphere.AI.Rag;
using BankSphere.AI.Rag.Generation;
using BankSphere.AI.Rag.Ingestion;
using BankSphere.AI.Rag.Readers;
using BankSphere.AI.Rag.Retrieval;
using Microsoft.AspNetCore.Http.Features;

namespace BankSphere.AI.Api;

internal static class KnowledgeEndpoints
{
    public static void MapPolicyKnowledge(this WebApplication app)
    {
        var group = app.MapGroup("/api/knowledge").RequireAuthorization("banking-reader").WithTags("Policy Knowledge");
        group.MapGet("/audit", ([AsParameters] OperationalAuditEndpoints.OperationalAuditFilters filters,
            HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.AuditAsync(access,
                new(filters.Actor, filters.Entity, filters.Domain, filters.EntityType, filters.Action, filters.From,
                    filters.To, filters.Outcome, filters.Correlation, filters.Offset ?? 0, filters.Limit ?? 25), token))))
            .RequireAuthorization("compliance-officer");
        group.MapGet("/documents", (string? search, KnowledgeClassification? classification, KnowledgeLifecycle? lifecycle,
            KnowledgeIndexState? indexState, int? offset, int? limit, string? sort,
            HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.ListAsync(
                access, search, classification, lifecycle, indexState, offset ?? 0, limit ?? 20, sort, token))));

        group.MapGet("/documents/{id:guid}", (Guid id, HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.DetailsAsync(access, id, token))));

        group.MapPatch("/documents/{id:guid}/metadata", (Guid id, KnowledgeMetadataRequest request,
            HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.UpdateMetadataAsync(access, id, request, token))))
            .RequireAuthorization("compliance-officer");

        group.MapPatch("/documents/{id:guid}/lifecycle", (Guid id, KnowledgeLifecycleRequest request,
            HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.SetLifecycleAsync(access, id, request, token))))
            .RequireAuthorization("compliance-officer");

        group.MapPost("/documents/{id:guid}/reindex", (Guid id, Guid revision, HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.ReindexAsync(access, id, revision, token))))
            .RequireAuthorization("compliance-officer");

        group.MapDelete("/documents/{id:guid}", (Guid id, Guid revision, HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) =>
            {
                await ingestion.DeleteAsync(access, id, revision, token);
                return Results.NoContent();
            })).RequireAuthorization("compliance-officer");

        group.MapPost("/documents", (HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) =>
            {
                const int maxRequest = PolicyDocumentReader.MaxFileBytes + 65536;
                if (http.Request.ContentLength > maxRequest)
                    throw new KnowledgeException(413, "knowledge.invalid_file_size");
                if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                    size.MaxRequestBodySize = maxRequest;
                if (!http.Request.HasFormContentType || http.Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
                    throw new KnowledgeException(415, "knowledge.multipart_required");

                var form = await http.Request.ReadFormAsync(new FormOptions
                {
                    MultipartBodyLengthLimit = maxRequest, ValueCountLimit = 32, ValueLengthLimit = 2048
                }, token);
                if (form.Files.Count != 1 || form.Files.GetFile("file") is not { } file)
                    throw new KnowledgeException(400, "knowledge.file_required");
                if (file.Length is <= 0 or > PolicyDocumentReader.MaxFileBytes)
                    throw new KnowledgeException(413, "knowledge.invalid_file_size");
                var id = Guid.Empty;
                if ((form.ContainsKey("documentId") && (!Guid.TryParse(form["documentId"], out id) || id == Guid.Empty))
                    || !DateOnly.TryParseExact(form["effectiveDate"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var effective)
                    || !Enum.TryParse<KnowledgeClassification>(form["classification"], ignoreCase: true, out var classification))
                    throw new KnowledgeException(400, "knowledge.invalid_metadata");

                Guid? revision = null;
                if (form.ContainsKey("revision"))
                {
                    if (!Guid.TryParse(form["revision"], out var parsed) || parsed == Guid.Empty)
                        throw new KnowledgeException(400, "knowledge.invalid_metadata");
                    revision = parsed;
                }
                var policies = form["accessPolicies"].ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                var metadata = new KnowledgeMetadata(id, form["source"].ToString(), form["version"].ToString(), effective, classification, policies);
                var content = new byte[checked((int)file.Length)];
                await using var stream = file.OpenReadStream();
                await stream.ReadExactlyAsync(content, token);
                var indexed = await ingestion.IngestAsync(access, metadata, file.FileName, content, revision, token);
                return indexed.Changed ? Results.Created($"/api/knowledge/documents/{indexed.Document.Metadata.DocumentId:D}/status", indexed)
                    : Results.Ok(indexed);
            })).RequireAuthorization("compliance-officer").DisableAntiforgery();

        group.MapGet("/documents/{id:guid}/status", (Guid id, HttpContext http, KnowledgeCaller caller, PolicyIngestion ingestion) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await ingestion.StatusAsync(access, id, token))));

        group.MapPost("/search", (KnowledgeQuery query, HttpContext http, KnowledgeCaller caller, PolicyRetrieval retrieval) =>
            ExecuteAsync(http, caller, async (access, token) =>
                Results.Ok(await retrieval.SearchAsync(access, KnowledgeQueryPlanner.Plan(query), token))));

        group.MapPost("/ask", (KnowledgeQuery query, HttpContext http, KnowledgeCaller caller, GroundedPolicyAnswer answer) =>
            ExecuteAsync(http, caller, async (access, token) => Results.Ok(await answer.AskAsync(access, query, token))));
    }

    private static async Task<IResult> ExecuteAsync(HttpContext http, KnowledgeCaller caller,
        Func<KnowledgeAccess, CancellationToken, Task<IResult>> run)
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var access = await caller.ResolveAsync(http.User) ?? throw new KnowledgeException(403, "knowledge.tenant_required");
            return await run(access with { ActorId = http.User.FindFirstValue("sub"), CorrelationId = http.TraceIdentifier },
                http.RequestAborted);
        }
        catch (KnowledgeException error) { return Problem(http, error.Status, error.Code); }
        catch (ChatFailureException error) { return ChatEndpoints.Problem(error.Failure, http); }
        catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested)
        {
            return Problem(http, 504, "knowledge.timeout");
        }
        catch (BadHttpRequestException error) { return Problem(http, error.StatusCode, "knowledge.invalid_request"); }
        catch (InvalidDataException) { return Problem(http, 400, "knowledge.invalid_request"); }
    }

    private static IResult Problem(HttpContext http, int status, string code) =>
        Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = http.TraceIdentifier
        });
}
