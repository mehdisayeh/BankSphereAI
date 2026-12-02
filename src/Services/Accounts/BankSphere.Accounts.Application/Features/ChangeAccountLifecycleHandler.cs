using BankSphere.Accounts.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Application;

public sealed record AccountBalance(Guid AccountId, decimal BookedBalance, decimal AvailableBalance,
    decimal PendingAmount, string Currency, DateTimeOffset AsOfUtc, BalanceSource Source, string LedgerReference);

public sealed record AccountLifecycleUpdated(Guid Id, long Version);

public enum AccountAction { Activate, Suspend, Freeze, Unfreeze, Close, AddRestriction, RemoveRestriction }

public sealed record ChangeAccountLifecycle(long ExpectedVersion, string? Reason, string? RestrictionType,
    DateTimeOffset? ExpiresAtUtc, Guid? RestrictionId);

public interface IAccountActivationEvidence
{
    AccountEligibility? Find(Guid accountId, Guid customerId);
}

public sealed class ChangeAccountLifecycleHandler(IAccountRepository repository, IAccountActivationEvidence evidence, TimeProvider clock)
{
    public async Task<AccountDetails> Handle(Guid id, AccountAction action, ChangeAccountLifecycle command,
        RequestActor actor, CancellationToken ct)
    {
        actor.Require(action is AccountAction.Freeze or AccountAction.Unfreeze or AccountAction.AddRestriction
            or AccountAction.RemoveRestriction ? "compliance-officer" : "banking-operator");
        Guard.Against(command.ExpectedVersion < 1, "account.expected_version", "Expected version must be positive.");
        var account = await Find(id, ct);
        Guard.Against(account.Version != command.ExpectedVersion, "account.version", "Reload the account before changing it.", FailureKind.Conflict);
        var now = clock.GetUtcNow();
        switch (action)
        {
            case AccountAction.Activate:
                account.ActivateAccount(evidence.Find(id, account.PrimaryOwnerId)
                    ?? throw new BusinessException("account.eligibility", "Verified activation evidence is unavailable.", FailureKind.Conflict),
                    actor.Subject, now);
                break;
            case AccountAction.Suspend:
                account.SuspendAccount(Guard.Text(command.Reason, "Reason"), actor.Subject, now);
                break;
            case AccountAction.Freeze:
                account.FreezeAccount(Guard.Text(command.Reason, "Reason"), actor.Subject, now);
                break;
            case AccountAction.Unfreeze:
                account.UnfreezeAccount(Guard.Text(command.Reason, "Reason"), actor.Subject, now);
                break;
            case AccountAction.Close:
                account.CloseAccount(await repository.FindBalanceAsync(id, ct)
                    ?? throw new BusinessException("account.closure_balance", "A ledger projection is required.", FailureKind.Conflict),
                    Guard.Text(command.Reason, "Reason"), actor.Subject, now);
                break;
            case AccountAction.AddRestriction:
                account.AddRestriction(Guard.Text(command.RestrictionType, "Restriction type"),
                    Guard.Text(command.Reason, "Reason"), command.ExpiresAtUtc, actor.Subject, now);
                break;
            case AccountAction.RemoveRestriction:
                account.RemoveRestriction(Guard.Id(command.RestrictionId.GetValueOrDefault(), "Restriction"),
                    Guard.Text(command.Reason, "Reason"), actor.Subject, now);
                break;
            default:
                throw new BusinessException("account.action", "Unknown account action.");
        }
        await repository.SaveAsync(ct);
        return AccountDetails.From(account);
    }

    private async Task<BankAccount> Find(Guid id, CancellationToken ct) =>
        await repository.FindAsync(id, ct)
        ?? throw new BusinessException("account.not_found", "Account does not exist.", FailureKind.NotFound);
}
