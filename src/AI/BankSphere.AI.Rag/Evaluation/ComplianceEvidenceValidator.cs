using BankSphere.AI.Contracts;

namespace BankSphere.AI.Rag.Evaluation;

public static class ComplianceEvidenceValidator
{
    public static bool Matches(ComplianceAssessment assessment, IReadOnlyList<KnowledgeSearchHit> allowed) =>
        assessment.Citations.All(citation => allowed.Any(hit =>
            PolicyCitationValidator.SafeForContext(hit) && hit.ChunkId == citation.ChunkId
            && hit.Metadata.DocumentId == citation.DocumentId && hit.Metadata.Version == citation.Version
            && ComplianceCitation.Hash(hit.Text) == citation.ContentHash));
}
