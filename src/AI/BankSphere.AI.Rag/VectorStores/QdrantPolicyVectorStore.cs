using BankSphere.AI.Contracts;
using Grpc.Core;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using static Qdrant.Client.Grpc.Conditions;

namespace BankSphere.AI.Rag.VectorStores;

public sealed class QdrantPolicyVectorStore(Func<QdrantClient> clientFactory, KnowledgeOptions options) : IKnowledgeVectorStore, IDisposable
{
    private readonly SemaphoreSlim setup = new(1, 1);
    private volatile bool initialized;

    public Task UpsertAsync(string tenant, KnowledgeMetadata metadata, IReadOnlyList<VectorPoint> chunks, CancellationToken token) =>
        ExecuteAsync(async client =>
        {
            var acl = new ListValue();
            acl.Values.AddRange(metadata.AccessPolicies.Select(policy => (Value)policy));
            var points = chunks.Select(point => new PointStruct
            {
                Id = point.Chunk.Id,
                Vectors = point.Vector,
                Payload =
                {
                    ["tenant"] = tenant,
                    ["generation"] = point.Chunk.Generation.ToString("D"),
                    ["document_id"] = metadata.DocumentId.ToString("D"),
                    ["source"] = metadata.Source,
                    ["version"] = metadata.Version,
                    ["classification"] = metadata.Classification.ToString(),
                    ["effective_day"] = metadata.EffectiveDate.DayNumber,
                    ["acl"] = new Value { ListValue = acl },
                    ["location"] = point.Chunk.Location,
                    ["text"] = point.Chunk.Text
                }
            }).ToArray();
            return await client.UpsertAsync(options.Collection, points, wait: true, cancellationToken: token);
        }, token);

    public Task DeleteAsync(string tenant, Guid generation, CancellationToken token) =>
        ExecuteAsync(client => client.DeleteAsync(options.Collection, new Filter
        {
            Must = { MatchKeyword("tenant", tenant), MatchKeyword("generation", generation.ToString("D")) }
        }, wait: true, cancellationToken: token), token);

    public async Task<IReadOnlyList<VectorHit>> SemanticAsync(float[] vector, KnowledgeFilter filter, int limit, CancellationToken token)
    {
        var result = await ExecuteAsync(client => client.QueryAsync(options.Collection, vector, filter: CreateFilter(filter),
            limit: (ulong)limit, payloadSelector: true, cancellationToken: token), token);
        return result.Select(item => new VectorHit(ReadChunk(item.Id, item.Payload), item.Score)).ToArray();
    }

    public async Task<IReadOnlyList<PolicyChunk>> KeywordAsync(string[] terms, KnowledgeFilter filter, int limit, CancellationToken token)
    {
        var conditions = CreateFilter(filter);
        conditions.Should.AddRange(terms.Select(term => MatchText("text", term)));
        var result = await ExecuteAsync(client => client.ScrollAsync(options.Collection, conditions, limit: (uint)limit,
            payloadSelector: true, cancellationToken: token), token);
        return result.Result.Select(item => ReadChunk(item.Id, item.Payload)).ToArray();
    }

    private static Filter CreateFilter(KnowledgeFilter filter)
    {
        if (!KnowledgeAccess.ValidTenant(filter.Tenant) || filter.Generations.Length == 0 || filter.Policies.Length == 0)
            throw new KnowledgeException(403, "knowledge.invalid_filter");
        return new Filter
        {
            Must =
            {
                MatchKeyword("tenant", filter.Tenant),
                Match("generation", filter.Generations.Select(generation => generation.ToString("D")).ToArray()),
                Match("acl", filter.Policies),
                Range("effective_day", new Qdrant.Client.Grpc.Range { Lte = filter.EffectiveOn.DayNumber })
            }
        };
    }

    private static PolicyChunk ReadChunk(PointId id, Google.Protobuf.Collections.MapField<string, Value> payload)
    {
        if (!Guid.TryParse(id.Uuid, out var chunkId) || !payload.TryGetValue("generation", out var generation)
            || !Guid.TryParse(generation.StringValue, out var generationId) || !payload.TryGetValue("location", out var location)
            || !payload.TryGetValue("text", out var text) || text.StringValue is not { Length: > 0 and <= 1400 })
            throw new KnowledgeException(502, "knowledge.invalid_index");
        return new PolicyChunk(chunkId, generationId, location.StringValue, text.StringValue);
    }

    private async Task<T> ExecuteAsync<T>(Func<QdrantClient, Task<T>> operation, CancellationToken token)
    {
        try
        {
            var client = clientFactory();
            await EnsureCollectionAsync(client, token);
            return await operation(client);
        }
        catch (RpcException error) when (error.StatusCode == StatusCode.Cancelled && token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (RpcException)
        {
            throw new KnowledgeException(503, "knowledge.index_unavailable");
        }
    }

    private async Task EnsureCollectionAsync(QdrantClient client, CancellationToken token)
    {
        if (initialized)
            return;
        await setup.WaitAsync(token);
        try
        {
            if (initialized)
                return;
            if (!await client.CollectionExistsAsync(options.Collection, token))
                await client.CreateCollectionAsync(options.Collection, new VectorParams
                {
                    Size = (ulong)options.Dimensions, Distance = Distance.Cosine
                }, cancellationToken: token);
            foreach (var (field, type) in new[] { ("tenant", PayloadSchemaType.Keyword), ("generation", PayloadSchemaType.Keyword),
                ("acl", PayloadSchemaType.Keyword), ("effective_day", PayloadSchemaType.Integer), ("text", PayloadSchemaType.Text) })
                await client.CreatePayloadIndexAsync(options.Collection, field, type, wait: true, cancellationToken: token);
            initialized = true;
        }
        finally { setup.Release(); }
    }

    public void Dispose() => setup.Dispose();
}
