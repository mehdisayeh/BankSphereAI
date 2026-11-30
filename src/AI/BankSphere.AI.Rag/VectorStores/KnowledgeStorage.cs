using BankSphere.AI.Contracts;

namespace BankSphere.AI.Rag.VectorStores;

public sealed record IndexedDocument(KnowledgeDocumentStatus Status, Guid Generation, string Profile, IReadOnlyList<Guid> StaleGenerations);
public sealed record PolicyChunk(Guid Id, Guid Generation, string Location, string Text);
public sealed record VectorPoint(PolicyChunk Chunk, float[] Vector);
public sealed record VectorHit(PolicyChunk Chunk, double Score);
public sealed record KnowledgeFilter(string Tenant, Guid[] Generations, string[] Policies, DateOnly EffectiveOn);

public interface IKnowledgeVectorStore
{
    Task UpsertAsync(string tenant, KnowledgeMetadata metadata, IReadOnlyList<VectorPoint> chunks, CancellationToken token);
    Task DeleteAsync(string tenant, Guid generation, CancellationToken token);
    Task<IReadOnlyList<VectorHit>> SemanticAsync(float[] vector, KnowledgeFilter filter, int limit, CancellationToken token);
    Task<IReadOnlyList<PolicyChunk>> KeywordAsync(string[] terms, KnowledgeFilter filter, int limit, CancellationToken token);
}
