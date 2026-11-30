using System.Security.Cryptography;
using System.Text;
using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Chunking;
using BankSphere.AI.Rag.Embeddings;
using BankSphere.AI.Rag.Readers;
using BankSphere.AI.Rag.VectorStores;

namespace BankSphere.AI.Rag.Ingestion;

public sealed class PolicyIngestion(KnowledgeCatalog catalog, IKnowledgeVectorStore vectors,
    IPolicyEmbeddingProvider embeddings, KnowledgeOptions options, TimeProvider clock)
{
    public async Task<KnowledgeUploadResult> IngestAsync(KnowledgeAccess access, KnowledgeMetadata input, string fileName,
        byte[] content, CancellationToken token)
    {
        if (!access.Policies.Contains("compliance-officer"))
            throw new KnowledgeException(403, "knowledge.upload_forbidden");
        PolicyDocumentReader.ValidateFile(fileName, content);
        var metadata = Normalize(access, input);
        var hash = Convert.ToHexString(SHA256.HashData(content));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(options.Timeout);
        var work = deadline.Token;
        await catalog.UploadGate.WaitAsync(work);
        try
        {
            var existing = await catalog.FindAsync(access.Tenant, metadata.DocumentId, work);
            if (existing is not null && !access.Allows(existing.Status.Metadata))
                throw new KnowledgeException(404, "knowledge.document_not_found");
            if (existing is not null)
                existing = await CleanupAsync(access.Tenant, existing, work);
            if (existing is not null && existing.Status.ContentHash == hash && existing.Profile == options.Profile
                && SameMetadata(existing.Status.Metadata, metadata))
                return new KnowledgeUploadResult(existing.Status, false);
            if (existing is null && (await catalog.ListAsync(access.Tenant, work)).Count >= options.MaxDocumentsPerTenant)
                throw new KnowledgeException(409, "knowledge.document_limit");

            var generation = Guid.NewGuid();
            var chunks = PolicyChunker.Split(PolicyDocumentReader.Read(fileName, content, work), generation);
            var points = new List<VectorPoint>(chunks.Count);
            foreach (var batch in chunks.Chunk(16))
            {
                var generated = await embeddings.GenerateAsync(batch.Select(chunk => chunk.Text).ToArray(), work);
                ValidateVectors(generated, batch.Length, options.Dimensions);
                points.AddRange(batch.Select((chunk, index) => new VectorPoint(chunk, generated[index])));
            }

            var status = new KnowledgeDocumentStatus(metadata, hash, chunks.Count, clock.GetUtcNow());
            IReadOnlyList<Guid> stale = existing is null ? [] : [.. existing.StaleGenerations, existing.Generation];
            var indexed = new IndexedDocument(status, generation, options.Profile, stale);
            try
            {
                await vectors.UpsertAsync(access.Tenant, metadata, points, work);
                await catalog.SaveAsync(access.Tenant, indexed, work);
            }
            catch
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await TryDeleteAsync(access.Tenant, generation, cleanup.Token);
                throw;
            }
            await CleanupAsync(access.Tenant, indexed, work);
            return new KnowledgeUploadResult(status, true);
        }
        finally { catalog.UploadGate.Release(); }
    }

    public async Task<KnowledgeDocumentStatus> StatusAsync(KnowledgeAccess access, Guid id, CancellationToken token)
    {
        var document = await catalog.FindAsync(access.Tenant, id, token);
        return document is not null && access.Allows(document.Status.Metadata) ? document.Status
            : throw new KnowledgeException(404, "knowledge.document_not_found");
    }

    private async Task<IndexedDocument> CleanupAsync(string tenant, IndexedDocument document, CancellationToken token)
    {
        if (document.StaleGenerations.Count == 0)
            return document;
        var remaining = new List<Guid>();
        foreach (var generation in document.StaleGenerations)
            if (!await TryDeleteAsync(tenant, generation, token))
                remaining.Add(generation);
        var cleaned = document with { StaleGenerations = remaining };
        try { await catalog.SaveAsync(tenant, cleaned, token); }
        catch (Exception error) when (error is KnowledgeException or OperationCanceledException) { return document; }
        return cleaned;
    }

    private async Task<bool> TryDeleteAsync(string tenant, Guid generation, CancellationToken token)
    {
        try
        {
            await vectors.DeleteAsync(tenant, generation, token);
            return true;
        }
        catch (Exception error) when (error is KnowledgeException or OperationCanceledException) { return false; }
    }

    private static KnowledgeMetadata Normalize(KnowledgeAccess access, KnowledgeMetadata input)
    {
        var source = input.Source?.Trim();
        var version = input.Version?.Trim();
        var policies = input.AccessPolicies?.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (source is not { Length: >= 1 and <= 150 } || version is not { Length: >= 1 and <= 40 }
            || source.Any(char.IsControl) || version.Any(char.IsControl)
            || PolicyPrivacy.Redact(source) != source || PolicyPrivacy.Redact(version) != version
            || input.EffectiveDate == default || !Enum.IsDefined(input.Classification)
            || policies is not { Length: >= 1 and <= 6 } || !policies.All(AllowedPolicy)
            || !policies.Contains("compliance-officer", StringComparer.Ordinal)
            || input.Classification == KnowledgeClassification.Restricted && policies.Contains("banking-reader", StringComparer.Ordinal))
            throw new KnowledgeException(400, "knowledge.invalid_metadata");
        var id = input.DocumentId == Guid.Empty
            ? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{access.Tenant}\n{source}")).AsSpan(0, 16))
            : input.DocumentId;
        return input with { DocumentId = id, Source = source, Version = version, AccessPolicies = policies };
    }

    private static bool AllowedPolicy(string policy) => policy is "banking-reader" or "banking-operator" or "fraud-reviewer"
        or "credit-officer" or "compliance-officer" or "simulator";

    private static bool SameMetadata(KnowledgeMetadata previous, KnowledgeMetadata next) =>
        previous.Source == next.Source && previous.Version == next.Version && previous.EffectiveDate == next.EffectiveDate
        && previous.Classification == next.Classification && previous.AccessPolicies.SequenceEqual(next.AccessPolicies, StringComparer.Ordinal);

    internal static void ValidateVectors(IReadOnlyList<float[]> vectors, int count, int dimensions)
    {
        if (vectors.Count != count || vectors.Any(vector => vector.Length != dimensions || vector.Any(value => !float.IsFinite(value))
            || vector.All(value => value == 0)))
            throw new KnowledgeException(502, "knowledge.invalid_embeddings");
    }
}
