using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Embeddings;
using BankSphere.AI.Rag.Ingestion;
using BankSphere.AI.Rag.Reranking;
using BankSphere.AI.Rag.VectorStores;

namespace BankSphere.AI.Rag.Retrieval;

public sealed class PolicyRetrieval(KnowledgeCatalog catalog, IKnowledgeVectorStore vectors,
    IPolicyEmbeddingProvider embeddings, KnowledgeOptions options, TimeProvider clock)
{
    internal async Task<bool> IsCurrentAsync(KnowledgeAccess access, KnowledgeSearchHit hit, CancellationToken token)
    {
        var current = await catalog.FindAsync(access.Tenant, hit.Metadata.DocumentId, token);
        return current is not null && current.Generation == hit.Generation && current.Lifecycle == KnowledgeLifecycle.Active
            && current.Profile == options.Profile && access.Allows(current.Status.Metadata)
            && current.Status.Metadata.EffectiveDate <= DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
    }

    public async Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(KnowledgeAccess access, KnowledgeQueryPlan plan, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(options.Timeout);
        var work = timeout.Token;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var documents = (await catalog.ListAsync(access.Tenant, work))
            .Where(IsAllowed).ToDictionary(document => document.Generation);
        if (documents.Count == 0)
            return [];
        var filter = new KnowledgeFilter(access.Tenant, documents.Keys.ToArray(), access.Policies.ToArray(), today);

        var generated = await embeddings.GenerateAsync([plan.Text], work);
        PolicyIngestion.ValidateVectors(generated, 1, options.Dimensions);
        var dense = vectors.SemanticAsync(generated[0], filter, 32, work);
        var lexical = vectors.KeywordAsync(plan.Terms, filter, 128, work);
        await Task.WhenAll(dense, lexical);
        var hits = new List<KnowledgeSearchHit>(6);
        foreach (var candidate in PolicyReranker.Rank(await dense, await lexical, plan.Terms, options.MinimumSemanticScore))
        {
            if (!documents.TryGetValue(candidate.Generation, out var found))
                continue;
            // Recheck the authoritative catalog so a superseded ACL or version cannot reach the model.
            var active = await catalog.FindAsync(access.Tenant, found.Status.Metadata.DocumentId, work);
            if (active is null || active.Generation != candidate.Generation || !IsAllowed(active))
                continue;
            hits.Add(new KnowledgeSearchHit(candidate.Id, active.Status.Metadata, candidate.Location, candidate.Text)
            {
                Generation = candidate.Generation
            });
            if (hits.Count == 6)
                break;
        }
        return hits;

        bool IsAllowed(IndexedDocument document)
        {
            var metadata = document.Status.Metadata;
            return document.Generation != Guid.Empty && document.Lifecycle == KnowledgeLifecycle.Active
                && document.Profile == options.Profile && metadata.EffectiveDate <= today && access.Allows(metadata)
                && (plan.DocumentId is null || metadata.DocumentId == plan.DocumentId)
                && (plan.Classification is null || metadata.Classification == plan.Classification);
        }
    }
}
