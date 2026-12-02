namespace BankSphere.SharedKernel;

public sealed class MutationOutcome
{
    public string Scope { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public int StatusCode { get; init; }
    public string? Location { get; init; }
    public string? ContentType { get; init; }
    public byte[] Body { get; init; } = [];
    public bool RequiresRead { get; init; }
}

public interface IMutationOutcomeStore
{
    Task<IMutationOutcomeTransaction> BeginAsync(string scope, CancellationToken cancellationToken);
    Task DeleteExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
}

public interface IMutationOutcomeTransaction : IAsyncDisposable
{
    MutationOutcome? Prior { get; }
    Task CommitAsync(MutationOutcome outcome, CancellationToken cancellationToken);
}
