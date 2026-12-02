using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Ingestion;

namespace BankSphere.AI.Infrastructure;

public sealed class AgentSessionService(IAgentSessionRepository sessions, IBankingSupportChat chat,
    PersistentStatePolicy policy, TimeProvider clock)
{
    public async Task<AgentSession> CreateAsync(string owner, CancellationToken token)
    {
        RequireOwner(owner);
        var now = clock.GetUtcNow();
        var session = new AgentSession(Guid.NewGuid(), owner, 1, now, now + policy.SessionLifetime, []) { LastActivityAtUtc = now };
        await sessions.CreateAsync(session, token);
        return session;
    }

    public async Task<AgentSession> GetAsync(Guid id, string owner, CancellationToken token)
    {
        RequireOwner(owner);
        return await sessions.GetAsync(id, owner, token) ?? throw new InvestigationWorkflowException(404, "session.not_found");
    }

    public async Task<SessionChatResponse> ChatAsync(Guid id, string owner, SessionChatRequest request, CancellationToken token)
    {
        if (request.Message is not { Length: >= 1 and <= 2048 } message || string.IsNullOrWhiteSpace(message))
            throw new InvestigationWorkflowException(400, "session.invalid_message");
        var current = await GetAsync(id, owner, token);
        if (current.Revision != request.Revision)
            throw new InvestigationWorkflowException(409, "session.conflict");

        var prompt = PolicyPrivacy.Redact(message);
        var answer = await chat.RunWithHistoryAsync(prompt, current.Messages, token);
        var response = PolicyPrivacy.Redact(answer.Answer);
        var bounded = response[..Math.Min(response.Length, 2048)];
        var updated = current with
        {
            Revision = current.Revision + 1,
            LastActivityAtUtc = clock.GetUtcNow(),
            Messages = [.. current.Messages.TakeLast(14), new("user", prompt), new("assistant", bounded)]
        };
        if (!await sessions.TryUpdateAsync(updated, current.Revision, token))
            throw new InvestigationWorkflowException(409, "session.conflict");
        return new SessionChatResponse(answer, updated.Revision);
    }

    public Task<ConversationPage> ListAsync(string owner, string? search, int offset, int limit, CancellationToken token)
    {
        RequireOwner(owner);
        if (offset < 0 || offset > int.MaxValue - 101 || limit is < 1 or > 100 || search?.Length > 120)
            throw new InvestigationWorkflowException(400, "session.invalid_query");
        return sessions.ListAsync(owner, search?.Trim() ?? "", offset, limit, token);
    }

    public async Task<ConversationSummary> RenameAsync(Guid id, string owner, RenameConversationRequest request,
        CancellationToken token)
    {
        var title = request.Title?.Trim();
        if (title is not { Length: >= 1 and <= 120 } || title.Any(char.IsControl))
            throw new InvestigationWorkflowException(400, "session.invalid_title");
        var current = await GetAsync(id, owner, token);
        var safeTitle = PolicyPrivacy.Redact(title);
        var updated = current with { Title = safeTitle[..Math.Min(safeTitle.Length, 120)], Revision = current.Revision + 1 };
        if (current.Revision != request.Revision || !await sessions.TryUpdateAsync(updated, current.Revision, token))
            throw new InvestigationWorkflowException(409, "session.conflict");
        return new(updated.Id, updated.Title, SqlAgentState.ConversationDescription(updated.Messages.Count),
            updated.Revision, updated.CreatedAtUtc, updated.LastActivityAtUtc ?? updated.CreatedAtUtc, updated.ExpiresAtUtc);
    }

    public async Task DeleteAsync(Guid id, string owner, long revision, CancellationToken token)
    {
        var current = await GetAsync(id, owner, token);
        if (current.Revision != revision || !await sessions.TryDeleteAsync(id, owner, revision, token))
            throw new InvestigationWorkflowException(409, "session.conflict");
    }

    private static void RequireOwner(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner) || owner.Length > 256)
            throw new InvestigationWorkflowException(403, "session.forbidden");
    }
}
