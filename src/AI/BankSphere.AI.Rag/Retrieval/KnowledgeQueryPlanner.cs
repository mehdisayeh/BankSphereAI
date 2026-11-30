using System.Text;
using System.Text.RegularExpressions;
using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Ingestion;

namespace BankSphere.AI.Rag.Retrieval;

public sealed record KnowledgeQueryPlan(string Text, string[] Terms, Guid? DocumentId, KnowledgeClassification? Classification);

public static partial class KnowledgeQueryPlanner
{
    private static readonly HashSet<string> StopWords = new(["what", "where", "which", "when", "does", "the", "and",
        "are", "for", "with", "from", "about", "how", "can", "policy", "should", "that", "this", "have", "must"], StringComparer.Ordinal);

    public static KnowledgeQueryPlan Plan(KnowledgeQuery query)
    {
        if (query.Query is not { Length: >= 1 and <= 1200 } raw || query.DocumentId == Guid.Empty
            || query.Classification is { } classification && !Enum.IsDefined(classification))
            throw new KnowledgeException(400, "knowledge.invalid_query");
        var normalized = PolicyPrivacy.Redact(string.Join(' ', raw.Normalize(NormalizationForm.FormKC)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        if (normalized.Length is 0 or > 1200 || normalized.Any(char.IsControl))
            throw new KnowledgeException(400, "knowledge.invalid_query");
        var terms = Words(normalized).Where(item => !StopWords.Contains(item) && item != "redacted")
            .Distinct(StringComparer.Ordinal).Take(12).ToArray();
        if (terms.Length == 0)
            throw new KnowledgeException(400, "knowledge.invalid_query");
        return new KnowledgeQueryPlan(normalized, terms, query.DocumentId, query.Classification);
    }

    public static IEnumerable<string> Words(string text) => Token().Matches(text.ToLowerInvariant())
        .Select(match => match.Value);

    [GeneratedRegex(@"[\p{L}\p{N}]{3,40}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Token();
}
