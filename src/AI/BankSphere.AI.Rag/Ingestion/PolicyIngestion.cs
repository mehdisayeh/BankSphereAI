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
    public Task<KnowledgeUploadResult> IngestAsync(KnowledgeAccess access, KnowledgeMetadata input, string fileName,
        byte[] content, CancellationToken token) => IngestAsync(access, input, fileName, content, null, token);

    public Task<KnowledgeUploadResult> IngestAsync(KnowledgeAccess access, KnowledgeMetadata input, string fileName,
        byte[] content, Guid? expectedRevision, CancellationToken token) =>
        WriteAsync(access, async work =>
        {
            PolicyDocumentReader.ValidateFile(fileName, content);
            var metadata = Normalize(access, input);
            var hash = Convert.ToHexString(SHA256.HashData(content));
            var existing = await catalog.FindAsync(access.Tenant, metadata.DocumentId, work);
            if (existing is not null)
            {
                EnsureVisible(access, existing);
                if (existing.Lifecycle == KnowledgeLifecycle.Archived)
                    throw new KnowledgeException(409, "knowledge.archived");
                if (existing.Pending is null && existing.Status.ContentHash == hash && existing.Profile == options.Profile
                    && SameMetadata(existing.Status.Metadata, metadata)
                    && (expectedRevision is null || existing.Chunks is not null))
                    return new KnowledgeUploadResult(existing.Status, false);
                CheckRevision(existing, expectedRevision);
                ValidateReplacement(existing, metadata, hash);
            }
            else if (expectedRevision is not null)
                throw Missing();
            else if ((await catalog.ListAsync(access.Tenant, work)).Count >= options.MaxDocumentsPerTenant)
                throw new KnowledgeException(409, "knowledge.document_limit");

            var generation = Guid.NewGuid();
            var chunks = PolicyChunker.Split(PolicyDocumentReader.Read(fileName, content, work), generation);
            var pending = new PendingKnowledgeIndex(metadata, hash, chunks, generation);
            var document = existing ?? new IndexedDocument(
                new KnowledgeDocumentStatus(metadata, "", 0, default), Guid.Empty, "", []);
            return await IndexAsync(access.Tenant, document, pending, work);
        }, token);

    public async Task<KnowledgeDocumentStatus> StatusAsync(KnowledgeAccess access, Guid id, CancellationToken token)
    {
        var document = await GetAsync(access, id, token);
        return document.Generation != Guid.Empty ? document.Status
            : throw new KnowledgeException(409, "knowledge.not_indexed");
    }

    public async Task<KnowledgeDocumentPage> ListAsync(KnowledgeAccess access, string? search, KnowledgeClassification? classification,
        KnowledgeLifecycle? lifecycle, KnowledgeIndexState? indexState, int offset, int limit, string? sort, CancellationToken token)
    {
        if (offset < 0 || limit is < 1 or > 100 || search?.Length > 150 || sort is not (null or "source" or "effectiveDate")
            || classification is { } level && !Enum.IsDefined(level) || lifecycle is { } state && !Enum.IsDefined(state)
            || indexState is { } index && !Enum.IsDefined(index))
            throw new KnowledgeException(400, "knowledge.invalid_catalog_query");
        var visible = (await catalog.ListAsync(access.Tenant, token))
            .Where(item => access.Allows(item.Status.Metadata)).Select(item => View(item, access))
            .Where(item => (classification is null || item.Metadata.Classification == classification)
                && (lifecycle is null || item.Lifecycle == lifecycle) && (indexState is null || item.IndexState == indexState)
                && (string.IsNullOrWhiteSpace(search) || item.Metadata.Source.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)
                    || item.Metadata.Version.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)));
        var ordered = sort == "effectiveDate"
            ? visible.OrderByDescending(item => item.Metadata.EffectiveDate)
            : visible.OrderBy(item => item.Metadata.Source, StringComparer.OrdinalIgnoreCase);
        var page = ordered.ThenBy(item => item.Metadata.DocumentId).Skip(offset).Take(limit + 1).ToArray();
        return new KnowledgeDocumentPage(page.Take(limit).ToArray(), page.Length > limit ? offset + limit : null);
    }

    public async Task<KnowledgeDocumentDetails> DetailsAsync(KnowledgeAccess access, Guid id, CancellationToken token)
    {
        var document = await GetAsync(access, id, token);
        return new KnowledgeDocumentDetails(View(document, access),
            (document.History ?? []).Where(item => access.Allows(item.Metadata)).ToArray(),
            document.Pending is { } pending && access.Allows(pending.Metadata) ? pending.Metadata : null);
    }

    public Task<KnowledgeUploadResult> ReindexAsync(KnowledgeAccess access, Guid id, Guid revision, CancellationToken token) =>
        WriteAsync(access, async work =>
        {
            var document = await GetAsync(access, id, work);
            CheckRevision(document, revision);
            if (document.Lifecycle == KnowledgeLifecycle.Archived)
                throw new KnowledgeException(409, "knowledge.archived");
            var metadata = document.Pending?.Metadata ?? document.Status.Metadata;
            if (!access.Allows(metadata))
                throw Missing();
            var chunks = document.Pending?.Chunks ?? document.Chunks
                ?? throw new KnowledgeException(409, "knowledge.source_reupload_required");
            return await IndexAsync(access.Tenant, document,
                Rebuild(metadata, document.Pending?.ContentHash ?? document.Status.ContentHash, chunks), work);
        }, token);

    public Task<KnowledgeUploadResult> UpdateMetadataAsync(KnowledgeAccess access, Guid id, KnowledgeMetadataRequest request,
        CancellationToken token) =>
        WriteAsync(access, async work =>
        {
            var document = await GetAsync(access, id, work);
            CheckRevision(document, request.Revision);
            if (document.Lifecycle == KnowledgeLifecycle.Archived || document.Pending is not null)
                throw new KnowledgeException(409, "knowledge.metadata_conflict");
            if (request.Classification is not { } classification)
                throw new KnowledgeException(400, "knowledge.invalid_metadata");
            var metadata = Normalize(access, new KnowledgeMetadata(id, document.Status.Metadata.Source,
                request.Version, request.EffectiveDate, classification, request.AccessPolicies));
            if (SameMetadata(document.Status.Metadata, metadata))
                return new KnowledgeUploadResult(document.Status, false);
            ValidateReplacement(document, metadata, document.Status.ContentHash);
            var chunks = document.Chunks ?? throw new KnowledgeException(409, "knowledge.source_reupload_required");
            return await IndexAsync(access.Tenant, document, Rebuild(metadata, document.Status.ContentHash, chunks), work);
        }, token);

    public Task<KnowledgeDocument> SetLifecycleAsync(KnowledgeAccess access, Guid id, KnowledgeLifecycleRequest request, CancellationToken token) =>
        WriteAsync(access, async work =>
        {
            var document = await GetAsync(access, id, work);
            CheckRevision(document, request.Revision);
            if (!Enum.IsDefined(request.Lifecycle))
                throw new KnowledgeException(400, "knowledge.invalid_lifecycle");
            if (document.Lifecycle == request.Lifecycle)
                return View(document, access);
            if (document.Lifecycle == KnowledgeLifecycle.Archived)
                throw new KnowledgeException(409, "knowledge.archived");
            document = document with { Revision = Guid.NewGuid(), Lifecycle = request.Lifecycle,
                ArchivedAtUtc = request.Lifecycle == KnowledgeLifecycle.Archived ? clock.GetUtcNow() : null };
            await catalog.SaveAsync(access.Tenant, document, work);
            return View(document, access);
        }, token);

    public Task<bool> DeleteAsync(KnowledgeAccess access, Guid id, Guid revision, CancellationToken token) =>
        WriteAsync(access, async work =>
        {
            var document = await GetAsync(access, id, work);
            CheckRevision(document, revision);
            if (DeleteEligibleAt(document) is not { } eligible || eligible > clock.GetUtcNow())
                throw new KnowledgeException(409, "knowledge.retention");
            var generations = document.StaleGenerations.Append(document.Generation);
            if (document.Pending is { } pending)
                generations = generations.Append(pending.Generation);
            foreach (var generation in generations.Where(value => value != Guid.Empty).Distinct())
                await vectors.DeleteAsync(access.Tenant, generation, work);
            work.ThrowIfCancellationRequested();
            catalog.Delete(access.Tenant, id);
            return true;
        }, token);

    private DateTimeOffset? DeleteEligibleAt(IndexedDocument document) =>
        options.ArchiveRetentionDays is { } days ? document.ArchivedAtUtc?.AddDays(days) : null;

    private KnowledgeDocument View(IndexedDocument document, KnowledgeAccess access) =>
        new(document.Status.Metadata, document.CurrentRevision, document.Lifecycle,
            document.Pending is { } pending && access.Allows(pending.Metadata)
                ? pending.Failed ? KnowledgeIndexState.Failed : KnowledgeIndexState.Pending
                : document.Profile == options.Profile ? KnowledgeIndexState.Indexed : KnowledgeIndexState.RequiresReindex,
            document.Generation == Guid.Empty ? null : document.Status, document.ArchivedAtUtc,
            DeleteEligibleAt(document), document.Lifecycle != KnowledgeLifecycle.Archived
                && (document.Chunks is not null || document.Pending is { } retry && access.Allows(retry.Metadata)));

    private async Task<IndexedDocument> GetAsync(KnowledgeAccess access, Guid id, CancellationToken token)
    {
        var document = await catalog.FindAsync(access.Tenant, id, token) ?? throw Missing();
        EnsureVisible(access, document);
        return document;
    }

    private static void EnsureVisible(KnowledgeAccess access, IndexedDocument document)
    {
        if (!access.Allows(document.Status.Metadata))
            throw Missing();
    }

    private static KnowledgeException Missing() => new(404, "knowledge.document_not_found");

    private static void CheckRevision(IndexedDocument document, Guid? revision)
    {
        if (revision != document.CurrentRevision)
            throw new KnowledgeException(409, "knowledge.revision_conflict");
    }

    private async Task<T> WriteAsync<T>(KnowledgeAccess access, Func<CancellationToken, Task<T>> action, CancellationToken token)
    {
        if (!access.Policies.Contains("compliance-officer"))
            throw new KnowledgeException(403, "knowledge.write_forbidden");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(options.Timeout);
        await catalog.UploadGate.WaitAsync(deadline.Token);
        try
        {
            await using var lease = await catalog.AcquireWriteLeaseAsync(access.Tenant, deadline.Token);
            return await action(deadline.Token);
        }
        finally { catalog.UploadGate.Release(); }
    }

    private static PendingKnowledgeIndex Rebuild(KnowledgeMetadata metadata, string hash, IReadOnlyList<PolicyChunk> chunks)
    {
        var generation = Guid.NewGuid();
        return new PendingKnowledgeIndex(metadata, hash,
            chunks.Select(chunk => chunk with { Id = Guid.NewGuid(), Generation = generation }).ToArray(), generation);
    }

    private void ValidateReplacement(IndexedDocument existing, KnowledgeMetadata metadata, string hash)
    {
        if (existing.Generation == Guid.Empty)
            return;
        if (!SameMetadata(existing.Status.Metadata, metadata)
            && metadata.EffectiveDate > DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
            throw new KnowledgeException(409, "knowledge.replacement_not_effective");
        if ((existing.History ?? []).Any(version => version.Metadata.Version == metadata.Version)
            || existing.Status.Metadata.Version == metadata.Version
                && (existing.Status.ContentHash != hash || !SameMetadata(existing.Status.Metadata, metadata)))
            throw new KnowledgeException(409, "knowledge.version_conflict");
    }

    private async Task<KnowledgeUploadResult> IndexAsync(string tenant, IndexedDocument document, PendingKnowledgeIndex pending,
        CancellationToken token)
    {
        var stale = document.Pending is { } previous
            ? document.StaleGenerations.Append(previous.Generation).ToArray() : document.StaleGenerations;
        document = document with { Pending = pending, Revision = Guid.NewGuid(), StaleGenerations = stale };
        await catalog.SaveAsync(tenant, document, token);
        var points = new List<VectorPoint>(pending.Chunks.Count);
        IndexedDocument indexed;
        try
        {
            foreach (var batch in pending.Chunks.Chunk(16))
            {
                var generated = await embeddings.GenerateAsync(batch.Select(chunk => chunk.Text).ToArray(), token);
                ValidateVectors(generated, batch.Length, options.Dimensions);
                points.AddRange(batch.Select((chunk, index) => new VectorPoint(chunk, generated[index])));
            }
            await vectors.UpsertAsync(tenant, pending.Metadata, points, token);
            var status = new KnowledgeDocumentStatus(pending.Metadata, pending.ContentHash, pending.Chunks.Count, clock.GetUtcNow());
            var history = document.History ?? [];
            if (document.Generation != Guid.Empty)
            {
                stale = [.. stale, document.Generation];
                if (!SameMetadata(document.Status.Metadata, status.Metadata) || document.Status.ContentHash != status.ContentHash)
                    history = [document.Status, .. history];
            }
            indexed = document with { Status = status, Generation = pending.Generation, Profile = options.Profile,
                Pending = null, History = history, Chunks = pending.Chunks, StaleGenerations = stale, Revision = Guid.NewGuid() };
            await catalog.SaveAsync(tenant, indexed, token);
        }
        catch
        {
            using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await catalog.SaveAsync(tenant, document with { Pending = pending with { Failed = true } }, recovery.Token); }
            catch (Exception error) when (error is KnowledgeException or OperationCanceledException) { }
            throw;
        }
        await CleanupAsync(tenant, indexed, token);
        return new KnowledgeUploadResult(indexed.Status, true);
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
