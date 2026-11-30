using System.Text.RegularExpressions;

namespace BankSphere.AI.Rag.Ingestion;

public static partial class PolicyPrivacy
{
    public static string Redact(string input) => SensitivePatterns().Replace(input, "[redacted]");

    [GeneratedRegex(@"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}|\b[A-Z]{2}\d{2}(?:[ -]?[A-Z0-9]){11,30}\b|(?<!\w)(?:[+\d][\d .()\-]{7,}\d)(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SensitivePatterns();
}
