using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public interface IBankingSupportChat
{
    Task<BankingSupportAnswer> RunAsync(string message, CancellationToken cancellationToken);
    Task<BankingSupportAnswer> RunWithHistoryAsync(string message, IReadOnlyList<AgentSessionMessage> history, CancellationToken token);
    IAsyncEnumerable<string> StreamAsync(string message, CancellationToken cancellationToken);
}
