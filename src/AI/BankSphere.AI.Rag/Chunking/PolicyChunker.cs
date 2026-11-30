using System.Text.RegularExpressions;
using BankSphere.AI.Rag.Ingestion;
using BankSphere.AI.Rag.Readers;
using BankSphere.AI.Rag.VectorStores;

namespace BankSphere.AI.Rag.Chunking;

public static partial class PolicyChunker
{
    private const int MaxChunk = 1400;

    public static IReadOnlyList<PolicyChunk> Split(IReadOnlyList<PolicySection> sections, Guid generation)
    {
        var result = new List<PolicyChunk>();
        string? heading = null;
        foreach (var section in sections)
        {
            var normalized = PolicyPrivacy.Redact(section.Text).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            foreach (var paragraph in Boundaries().Split(normalized))
            {
                var text = paragraph.Trim();
                if (text.Length == 0)
                    continue;
                if (text.StartsWith('#') && !text.Contains('\n'))
                {
                    heading = text.TrimStart('#', ' ');
                    if (heading.Length > 120)
                        heading = heading[..120];
                    continue;
                }
                while (text.Length > MaxChunk)
                {
                    var split = text.LastIndexOfAny(['.', '!', '?', '\n'], MaxChunk - 1, MaxChunk / 2);
                    if (split < 0)
                        split = text.LastIndexOf(' ', MaxChunk - 1, MaxChunk / 2);
                    var length = split < 0 ? MaxChunk : split + 1;
                    if (char.IsHighSurrogate(text[length - 1]))
                        length--;
                    Add(text[..length].Trim());
                    text = text[length..].TrimStart();
                }
                if (text.Length > 0)
                    Add(text);
            }

            void Add(string text)
            {
                if (result.Count >= 256)
                    throw new KnowledgeException(422, "knowledge.too_many_chunks");
                var location = heading is null ? section.Location : $"{section.Location} · {heading}";
                result.Add(new PolicyChunk(Guid.NewGuid(), generation, location, text));
            }
        }
        return result.Count == 0 ? throw new KnowledgeException(422, "knowledge.invalid_extracted_text") : result;
    }

    [GeneratedRegex(@"\n\s*\n|(?=\n#{1,6} )", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Boundaries();
}
