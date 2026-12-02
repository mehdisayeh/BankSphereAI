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
public sealed record KnowledgeSearchHit(Guid ChunkId, KnowledgeMetadata Metadata, string Location, string Text)
{
    [JsonIgnore]
    public Guid Generation { get; init; }
}
public sealed record KnowledgeAnswer(bool Supported, string Answer, IReadOnlyList<KnowledgeCitation> Citations);

[JsonConverter(typeof(JsonStringEnumConverter<KnowledgeLifecycle>))]
public enum KnowledgeLifecycle { Active, Inactive, Archived }

[JsonConverter(typeof(JsonStringEnumConverter<KnowledgeIndexState>))]
public enum KnowledgeIndexState { Pending, Indexed, Failed, RequiresReindex }

public sealed record KnowledgeDocument(KnowledgeMetadata Metadata, Guid Revision, KnowledgeLifecycle Lifecycle,
    KnowledgeIndexState IndexState, KnowledgeDocumentStatus? Indexed, DateTimeOffset? ArchivedAtUtc,
    DateTimeOffset? DeleteEligibleAtUtc, bool CanReindex);
public sealed record KnowledgeDocumentPage(IReadOnlyList<KnowledgeDocument> Items, int? NextOffset);
public sealed record KnowledgeDocumentDetails(KnowledgeDocument Document, IReadOnlyList<KnowledgeDocumentStatus> History,
    KnowledgeMetadata? PendingMetadata);
public sealed record KnowledgeLifecycleRequest(Guid Revision, KnowledgeLifecycle Lifecycle);
public sealed record KnowledgeMetadataRequest(Guid Revision, string Version, DateOnly EffectiveDate,
    KnowledgeClassification? Classification, IReadOnlyList<string> AccessPolicies);
