using BankSphere.AI.Rag.Retrieval;
using BankSphere.AI.Rag.VectorStores;

namespace BankSphere.AI.Rag.Reranking;

internal static class PolicyReranker
{
    public static IEnumerable<PolicyChunk> Rank(IReadOnlyList<VectorHit> semantic, IReadOnlyList<PolicyChunk> keyword,
        string[] terms, double minimumSemantic)
    {
        var dense = semantic.Where(hit => double.IsFinite(hit.Score) && hit.Score >= minimumSemantic).ToArray();
        var lexical = keyword.Select(chunk => (Chunk: chunk, Coverage: Coverage(chunk, terms)))
            .Where(item => item.Coverage > 0).OrderByDescending(item => item.Coverage)
            .ThenBy(item => item.Chunk.Id).ToArray();
        var ranks = dense.Select((hit, index) => (hit.Chunk, Score: 1.0 / (20 + index)))
            .Concat(lexical.Select((hit, index) => (hit.Chunk, Score: 1.0 / (20 + index))))
            .GroupBy(item => item.Chunk.Id);
        return ranks.Select(group =>
            {
                var chunk = group.First().Chunk;
                return (Chunk: chunk, Score: group.Sum(item => item.Score) + 0.04 * Coverage(chunk, terms));
            }).OrderByDescending(item => item.Score).ThenBy(item => item.Chunk.Id).Select(item => item.Chunk);
    }

    private static double Coverage(PolicyChunk chunk, string[] terms)
    {
        var words = KnowledgeQueryPlanner.Words(chunk.Text).ToHashSet(StringComparer.Ordinal);
        return (double)terms.Count(words.Contains) / terms.Length;
    }
}
