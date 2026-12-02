using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

public enum ApprovalDecision { Approve, Reject, RequestMoreEvidence }
[JsonConverter(typeof(JsonStringEnumConverter<HumanApprovalStatus>))]
public enum HumanApprovalStatus { Pending, Approved, Rejected, EvidenceRequested, Expired }

public sealed record ApprovalRequestView(Guid Id, Guid InvestigationId, Guid WorkflowId, long CheckpointVersion,
    InvestigationRoute Route, InvestigationNextStep Recommendation, HumanApprovalStatus Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc, string? DecidedBy, DateTimeOffset? DecidedAtUtc,
    string? DecisionCorrelationId);
public sealed record ApprovalDecisionRequest(long CheckpointVersion);

public sealed record AgentSessionMessage(string Role, string Text);
public sealed record AgentSession(Guid Id, string AuthorizedUserId, long Revision, DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc, IReadOnlyList<AgentSessionMessage> Messages)
{
    public string Title { get; init; } = "New conversation";
    public DateTimeOffset? LastActivityAtUtc { get; init; }
}

public sealed record ConversationSummary(Guid Id, string Title, string Summary, long Revision,
    DateTimeOffset CreatedAtUtc, DateTimeOffset LastActivityAtUtc, DateTimeOffset ExpiresAtUtc);
public sealed record ConversationPage(IReadOnlyList<ConversationSummary> Items, int? NextOffset);
public sealed record RenameConversationRequest(string? Title, long Revision);
public sealed record SessionChatRequest(string? Message, long Revision);
public sealed record SessionChatResponse(BankingSupportAnswer Answer, long Revision);
