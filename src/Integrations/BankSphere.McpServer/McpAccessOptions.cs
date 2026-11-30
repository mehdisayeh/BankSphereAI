using BankSphere.ServiceDefaults;

namespace BankSphere.McpServer;

public sealed class McpAccessOptions
{
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(8);
    public int RequestsPerMinute { get; set; } = 60;
    public Dictionary<string, McpGrant> Grants { get; set; } = new(StringComparer.Ordinal);
}

public sealed class McpGrant
{
    public Guid[] Cases { get; set; } = [];
    public Guid[] CreditApplications { get; set; } = [];
}

internal sealed class McpProofGate(IConfiguration configuration, TimeProvider clock)
{
    private readonly byte[]? key = BankingMcpProof.ReadKey(configuration["BankingMcp:ProofKey"]);
    private readonly HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(string Proof, DateTimeOffset Expires)> expiry = new();
    private readonly object gate = new();

    public bool TryAccept(string delegation, string? proof)
    {
        var now = clock.GetUtcNow();
        if (key is null || proof is null || !BankingMcpProof.Verify(key, delegation, proof, now))
            return false;
        lock (gate)
        {
            while (expiry.TryPeek(out var entry) && entry.Expires <= now)
            {
                expiry.Dequeue();
                seen.Remove(entry.Proof);
            }

            if (seen.Count >= 20000 || !seen.Add(proof))
                return false;
            expiry.Enqueue((proof, now.AddSeconds(36)));
            return true;
        }
    }
}