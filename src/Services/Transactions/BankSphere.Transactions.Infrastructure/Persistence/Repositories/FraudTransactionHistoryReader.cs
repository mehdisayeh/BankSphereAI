using BankSphere.Transactions.Application;
using BankSphere.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public sealed class FraudTransactionHistoryReader(TransactionsDbContext database) : IFraudTransactionHistory
{
    public async Task<FraudTransactionHistory?> GetAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var transactions = database.Transactions.AsNoTracking();
        var anchor = await transactions.Where(item => item.Id == transactionId)
            .Select(item => new
            {
                item.CustomerId, item.TransactionDateUtc, item.Direction, item.Amount.Currency,
                Beneficiary = item.Counterparty == null ? null : item.Counterparty.ProtectedAccountReference
            }).SingleOrDefaultAsync(cancellationToken);
        if (anchor is null)
            return null;

        var start = anchor.TransactionDateUtc < DateTimeOffset.MinValue.AddDays(90)
            ? DateTimeOffset.MinValue : anchor.TransactionDateUtc.AddDays(-90);
        var prior = transactions.Where(item => item.CustomerId == anchor.CustomerId
            && item.TransactionDateUtc >= start && item.TransactionDateUtc < anchor.TransactionDateUtc
            && item.Status == TransactionStatus.Booked);
        var peers = await prior.Where(item => item.Direction == anchor.Direction && item.Amount.Currency == anchor.Currency)
            .OrderByDescending(item => item.TransactionDateUtc).ThenBy(item => item.Id).Take(40)
            .Select(item => new FraudHistoryItem(item.Id, item.Amount.Amount, item.TransactionDateUtc))
            .ToArrayAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(anchor.Beneficiary) || anchor.Direction != TransactionDirection.Debit)
            return new FraudTransactionHistory(transactionId, anchor.CustomerId, peers, false, false, null);

        var beneficiaryHistory = prior.Where(item => item.Direction == TransactionDirection.Debit && item.Counterparty != null
            && item.Counterparty.ProtectedAccountReference != "");
        var previouslySeen = await beneficiaryHistory.AnyAsync(item =>
            EF.Functions.Collate(item.Counterparty!.ProtectedAccountReference, "Latin1_General_100_BIN2") == anchor.Beneficiary,
            cancellationToken);
        var comparisonId = await beneficiaryHistory.OrderByDescending(item => item.TransactionDateUtc).ThenBy(item => item.Id)
            .Select(item => (Guid?)item.Id).FirstOrDefaultAsync(cancellationToken);
        return new FraudTransactionHistory(transactionId, anchor.CustomerId, peers, true, previouslySeen, comparisonId);
    }
}
