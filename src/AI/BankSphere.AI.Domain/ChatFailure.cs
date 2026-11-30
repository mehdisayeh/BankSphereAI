namespace BankSphere.AI.Domain;

public enum ChatFailure
{
    InvalidMessage,
    BudgetExceeded,
    ProviderUnavailable,
    ProviderThrottled,
    TimedOut,
    InvalidProviderResponse
}

public sealed class ChatFailureException(ChatFailure failure) : Exception(failure.ToString())
{
    public ChatFailure Failure { get; } = failure;
}
