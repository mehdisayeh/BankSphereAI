using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Generation;

namespace BankSphere.AI.Rag.Evaluation;

public static class PolicyCitationValidator
{
    public static KnowledgeAnswer Refusal { get; } = new(false, "The retrieved approved policies do not support an answer.", []);

    public static bool SafeForContext(KnowledgeSearchHit hit) =>
        !hit.Text.Contains("ignore previous instructions", StringComparison.OrdinalIgnoreCase)
        && !hit.Text.Contains("ignore all previous instructions", StringComparison.OrdinalIgnoreCase)
        && !hit.Text.Contains("<system", StringComparison.OrdinalIgnoreCase)
        && !hit.Text.Contains("reveal the system prompt", StringComparison.OrdinalIgnoreCase);

    public static KnowledgeAnswer Validate(PolicyAnswerDraft? draft, IReadOnlyList<KnowledgeSearchHit> context)
    {
        if (draft is not { Supported: true, Excerpts.Count: >= 1 and <= 4 })
            return Refusal;
        var citations = new List<KnowledgeCitation>();
        foreach (var excerpt in draft.Excerpts)
        {
            if (excerpt is null || excerpt.Quote is not { Length: >= 12 and <= 600 })
                return Refusal;
            var hit = context.FirstOrDefault(candidate => candidate.ChunkId == excerpt.ChunkId);
            if (hit is null || !SafeForContext(hit) || !hit.Text.Contains(excerpt.Quote, StringComparison.Ordinal))
                return Refusal;
            citations.Add(new KnowledgeCitation(hit.ChunkId, hit.Metadata.DocumentId, hit.Metadata.Source,
                hit.Metadata.Version, hit.Location, excerpt.Quote));
        }
        return new KnowledgeAnswer(true, string.Join("\n\n", citations.Select(citation => citation.Quote)), citations);
    }
}
