using BankSphere.ServiceDefaults;

namespace BankSphere.A2AHost;

internal sealed class CompliancePeerOptions
{
    public const string Audience = "banksphere-compliance-a2a:v1";
    public string PublicEndpoint { get; set; } = "http://localhost:5087/a2a";
    public string KnowledgeOrigin { get; set; } = "http://localhost:5088/";
    public string? ProofKey { get; set; }
    public string? StateDirectory { get; set; }
    public TimeSpan WorkTimeout { get; set; } = TimeSpan.FromSeconds(12);
    public Dictionary<string, Guid[]> CasesBySubject { get; set; } = new(StringComparer.Ordinal);

    public void Validate(bool development)
    {
        if (!ValidUri(PublicEndpoint, "/a2a", development) || !ValidUri(KnowledgeOrigin, "/", development)
            || WorkTimeout <= TimeSpan.Zero || WorkTimeout > TimeSpan.FromMinutes(1)
            || (!development && (BankingMcpProof.ReadKey(ProofKey) is null || string.IsNullOrWhiteSpace(StateDirectory))))
            throw new InvalidOperationException("Invalid Compliance A2A host configuration.");
    }

    private static bool ValidUri(string value, string path, bool development) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == "https" || development && uri.Scheme == "http")
        && uri.AbsolutePath == path && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;
}

internal sealed class PeerAuthentication(CompliancePeerOptions options, TimeProvider clock)
{
    private readonly byte[]? key = BankingMcpProof.ReadKey(options.ProofKey);
    private readonly HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(string Proof, DateTimeOffset Expires)> expiry = new();

    public bool TryAccept(string delegation, string? proof)
    {
        var now = clock.GetUtcNow();
        if (key is null || proof is null || !BankingMcpProof.Verify(key, delegation, proof, now, CompliancePeerOptions.Audience))
            return false;
        lock (used)
        {
            while (expiry.TryPeek(out var entry) && entry.Expires <= now)
            {
                expiry.Dequeue();
                used.Remove(entry.Proof);
            }
            if (used.Count >= 20000 || !used.Add(proof))
                return false;
            expiry.Enqueue((proof, now.AddSeconds(36)));
            return true;
        }
    }
}
