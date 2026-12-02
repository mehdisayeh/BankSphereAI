using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Domain;

public sealed class AccountBalanceSnapshot
{
    private AccountBalanceSnapshot() { }
    public Money BookedBalance { get; private set; } = null!;
    public Money AvailableBalance { get; private set; } = null!;
    public Money PendingAmount { get; private set; } = null!;
    public DateTimeOffset AsOfUtc { get; private set; }
    public string LedgerReference { get; private set; } = "";
    public BalanceSource Source { get; private set; }

    public static AccountBalanceSnapshot FromProjection(Money booked, Money available, Money pending,
        DateTimeOffset asOfUtc, string reference, BalanceSource source)
    {
        ArgumentNullException.ThrowIfNull(booked);
        ArgumentNullException.ThrowIfNull(available);
        ArgumentNullException.ThrowIfNull(pending);
        Guard.Against(booked.Currency != available.Currency || booked.Currency != pending.Currency,
            "money.currency_mismatch", "Amounts must use the same currency.");
        // EF tracks each owned money value separately, including when a source uses the same zero for all three.
        return new() { BookedBalance = booked with { }, AvailableBalance = available with { }, PendingAmount = pending with { },
            AsOfUtc = Guard.Utc(asOfUtc), LedgerReference = Guard.Text(reference, "Projection reference"), Source = Guard.Defined(source) };
    }
}
