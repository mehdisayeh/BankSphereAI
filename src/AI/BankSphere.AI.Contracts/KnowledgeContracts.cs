using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<KnowledgeClassification>))]
public enum KnowledgeClassification { Internal, Restricted }

public sealed record KnowledgeMetadata(Guid DocumentId, string Source, string Version, DateOnly EffectiveDate,
    KnowledgeClassification Classification, IReadOnlyList<string> AccessPolicies);

public sealed record KnowledgeDocumentStatus(KnowledgeMetadata Metadata, string ContentHash, int ChunkCount, DateTimeOffset IndexedAtUtc);
public sealed record KnowledgeUploadResult(KnowledgeDocumentStatus Document, bool Changed);
public sealed record KnowledgeQuery(string? Query, Guid? DocumentId = null, KnowledgeClassification? Classification = null);
public sealed record KnowledgeCitation(Guid ChunkId, Guid DocumentId, string Source, string Version, string Location, string Quote);
public sealed record KnowledgeSearchHit(Guid ChunkId, KnowledgeMetadata Metadata, string Location, string Text);
public sealed record KnowledgeAnswer(bool Supported, string Answer, IReadOnlyList<KnowledgeCitation> Citations);
