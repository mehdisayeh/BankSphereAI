using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BankSphere.ServiceDefaults;

/// <summary>Issues a purpose-bound proof tied to a separately validated banking delegation.</summary>
public static class BankingMcpProof
{
    public const string DelegationHeader = "X-Banking-Delegation";

    public static byte[]? ReadKey(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
            return null;
        var key = Convert.FromBase64String(setting);
        return key.Length >= 32 ? key : throw new InvalidOperationException("The service proof key must contain at least 256 bits.");
    }

    public static string Create(byte[] key, string bankingToken, DateTimeOffset now, string audience = "banksphere-mcp:v1")
    {
        var payload = string.Concat(now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ".", Guid.NewGuid().ToString("N"));
        return $"{payload}.{Convert.ToHexString(Sign(key, bankingToken, payload, audience))}";
    }

    public static bool Verify(byte[] key, string bankingToken, string proof, DateTimeOffset now, string audience = "banksphere-mcp:v1")
    {
        if (proof.Length > 120 || bankingToken.Length is 0 or > 12000 || bankingToken.Any(char.IsWhiteSpace))
            return false;
        var fields = proof.Split('.');
        if (fields.Length != 3 || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var issued)
            || issued < now.ToUnixTimeSeconds() - 30 || issued > now.ToUnixTimeSeconds() + 5
            || !Guid.TryParseExact(fields[1], "N", out _) || fields[2].Length != 64)
            return false;
        Span<byte> supplied = stackalloc byte[32];
        if (Convert.FromHexString(fields[2], supplied, out _, out var written) != System.Buffers.OperationStatus.Done || written != 32)
            return false;
        return CryptographicOperations.FixedTimeEquals(supplied, Sign(key, bankingToken, $"{fields[0]}.{fields[1]}", audience));
    }

    private static byte[] Sign(byte[] key, string bankingToken, string payload, string audience)
    {
        var delegationHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bankingToken)));
        return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{audience}\n{payload}\n{delegationHash}"));
    }
}
