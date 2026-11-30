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
        var session = new AgentSession(Guid.NewGuid(), owner, 1, now, now + policy.SessionLifetime, []);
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
            Messages = [.. current.Messages.TakeLast(14), new("user", prompt), new("assistant", bounded)]
        };
        if (!await sessions.TryUpdateAsync(updated, current.Revision, token))
            throw new InvestigationWorkflowException(409, "session.conflict");
        return new SessionChatResponse(answer, updated.Revision);
    }

    private static void RequireOwner(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner) || owner.Length > 256)
            throw new InvestigationWorkflowException(403, "session.forbidden");
    }
}
