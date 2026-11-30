namespace BankSphere.AI.Infrastructure;

public sealed class BankingAiOptions
{
    public string? Endpoint { get; set; }
    public string? Deployment { get; set; }
    public string? ManagedIdentityClientId { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(45);
    public int MaxRetries { get; set; } = 1;
    public int MaxMessageBytes { get; set; } = 8192;
    public int MaxInputTokensPerRun { get; set; } = 48000;
    public int MaxOutputTokensPerCall { get; set; } = 512;
    public int MaxOutputTokensPerRun { get; set; } = 3072;
    public int MaxModelCalls { get; set; } = 3;
    public decimal InputUsdPerMillionTokens { get; set; }
    public decimal OutputUsdPerMillionTokens { get; set; }
    public decimal MaxUsdPerRun { get; set; } = 0.10m;

    internal bool Configured => !string.IsNullOrWhiteSpace(Endpoint) || !string.IsNullOrWhiteSpace(Deployment);

    internal bool IsValid() =>
        (!Configured || (Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment) && !string.IsNullOrWhiteSpace(Deployment)
            && InputUsdPerMillionTokens > 0 && OutputUsdPerMillionTokens > 0))
        && (string.IsNullOrWhiteSpace(ManagedIdentityClientId) || Guid.TryParse(ManagedIdentityClientId, out _))
        && Timeout > TimeSpan.Zero && Timeout <= TimeSpan.FromMinutes(5)
        && MaxRetries is >= 0 and <= 3 && MaxModelCalls is >= 1 and <= 8
        && MaxMessageBytes is >= 1 and <= 32768 && MaxInputTokensPerRun is >= 1 and <= 1000000
        && MaxOutputTokensPerCall is >= 1 and <= 32768 && MaxOutputTokensPerRun >= MaxOutputTokensPerCall
        && InputUsdPerMillionTokens is >= 0 and <= 1000000 && OutputUsdPerMillionTokens is >= 0 and <= 1000000
        && MaxUsdPerRun > 0;
}
