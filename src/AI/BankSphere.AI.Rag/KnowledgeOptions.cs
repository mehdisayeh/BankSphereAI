using BankSphere.AI.Contracts;

namespace BankSphere.AI.Rag;

public sealed class KnowledgeOptions
{
    public string Collection { get; set; } = "banksphere_policies_v1";
    public string? CatalogDirectory { get; set; }
    public string? EmbeddingDeployment { get; set; }
    public string? EmbeddingProfile { get; set; }
    public int Dimensions { get; set; } = 1536;
    public double MinimumSemanticScore { get; set; } = 0.35;
    public int MaxDocumentsPerTenant { get; set; } = 200;
    public int? ArchiveRetentionDays { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(45);
    public Dictionary<string, string> TenantBySubject { get; set; } = new(StringComparer.Ordinal);

    public string Profile => $"{EmbeddingProfile ?? EmbeddingDeployment ?? "unconfigured"}:{Dimensions}:paragraphs-v1:pii-v1";

    public bool IsValid() => !string.IsNullOrWhiteSpace(Collection) && Collection.Length <= 100
        && Dimensions is >= 1 and <= 4096 && MinimumSemanticScore is >= 0 and <= 1
        && MaxDocumentsPerTenant is >= 1 and <= 1000 && Timeout > TimeSpan.Zero && Timeout <= TimeSpan.FromMinutes(5)
        && (ArchiveRetentionDays is null or >= 1 and <= 36500)
        && TenantBySubject.All(entry => !string.IsNullOrWhiteSpace(entry.Key) && KnowledgeAccess.ValidTenant(entry.Value));
}

public sealed record KnowledgeAccess(string Tenant, IReadOnlySet<string> Policies)
{
    public string? ActorId { get; init; }
    public string? CorrelationId { get; init; }

    public static bool ValidTenant(string? value) => value is { Length: >= 1 and <= 64 } && value.All(ch =>
        ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    public bool Allows(KnowledgeMetadata document) => document.AccessPolicies.Any(Policies.Contains);
}

public sealed class KnowledgeException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
