using BankSphere.Accounts.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Application;

public sealed class GetAccountByIdHandler(IAccountRepository repository)
{
    public async Task<AccountDetails> Handle(Guid id, CancellationToken ct) =>
        AccountDetails.From(await FindAsync(id, ct));

    public async Task<AccountBalance> Balance(Guid id, CancellationToken ct)
    {
        var account = await FindAsync(id, ct);
        var snapshot = await repository.FindBalanceAsync(id, ct)
            ?? throw new BusinessException("account.balance_unavailable", "No balance projection exists.", FailureKind.NotFound);
        Guard.Against(snapshot.BookedBalance.Currency != account.Currency, "account.balance_currency",
            "The projection currency does not match the account.", FailureKind.Conflict);
        return new(id, snapshot.BookedBalance.Amount, snapshot.AvailableBalance.Amount, snapshot.PendingAmount.Amount,
            snapshot.BookedBalance.Currency.Code, snapshot.AsOfUtc, snapshot.Source, snapshot.LedgerReference);
    }

    public async Task<AccountStatusHistory[]> History(Guid id, CancellationToken ct) =>
        (await FindAsync(id, ct)).StatusHistory.OrderBy(item => item.Version.HasValue)
            .ThenBy(item => item.Version).ThenBy(item => item.ChangedAtUtc)
            .ThenBy(item => item.PreviousStatus != item.NewStatus).ThenBy(item => item.Id).ToArray();

    private async Task<BankAccount> FindAsync(Guid id, CancellationToken ct) =>
        await repository.FindAsync(Guard.Id(id, "Account"), ct)
        ?? throw new BusinessException("account.not_found", "Account does not exist.", FailureKind.NotFound);
}
