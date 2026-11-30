using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<ComplianceDisposition>))]
public enum ComplianceDisposition { NeedsManualReview, ApprovedPolicyEvidenceAvailable }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComplianceAssessmentRequest(int Version, Guid ExecutionId, Guid CaseId, string Topic)
{
    public const int CurrentVersion = 1;
    public const string Skill = "banksphere.compliance.assess.v1";
    public const string PolicyTopic = "customer-due-diligence";
    public const string PolicyQuery = "customer due diligence KYC enhanced compliance review";

    public string TaskIdFor(string subject) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{ExecutionId:N}\n{subject}")));

    public bool IsValid() => Version == CurrentVersion && ExecutionId != Guid.Empty && CaseId != Guid.Empty && Topic == PolicyTopic;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComplianceAssessment(int Version, Guid ExecutionId, Guid CaseId, [property: JsonRequired] ComplianceDisposition Disposition,
    IReadOnlyList<ComplianceCitation> Citations);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComplianceCitation(Guid ChunkId, Guid DocumentId, string Version, string ContentHash)
{
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
