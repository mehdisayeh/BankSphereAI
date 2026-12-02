using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed class CopilotEvidenceReader(IFraudReadGateway reads, IInvestigationMcp? mcp = null)
{
    public async Task<CopilotEvidence?> ReadAsync(CopilotEntityType type, Guid id, Func<Guid, bool> canReadTransaction,
        CancellationToken token)
    {
        try
        {
            FraudTransaction transaction;
            switch (type)
            {
                case CopilotEntityType.Transaction:
                    transaction = await reads.GetTransactionDetailsAsync(id, token);
                    if (transaction.Id != id)
                        return null;
                    break;
                case CopilotEntityType.FraudInvestigation:
                    var evidence = mcp is null ? await reads.GetFraudCaseEvidenceAsync(id, token)
                        : await mcp.EvidenceAsync(id, token);
                    if (evidence.CaseId != id || !canReadTransaction(evidence.TransactionId))
                        return null;
                    transaction = mcp is null ? await reads.GetTransactionDetailsAsync(evidence.TransactionId, token)
                        : await mcp.TransactionAsync(id, token);
                    if (transaction.Id != evidence.TransactionId || transaction.AccountId != evidence.AccountId
                        || transaction.CustomerId != evidence.CustomerId)
                        return null;
                    break;
                default:
                    return null;
            }
            return transaction.IsSynthetic && transaction.Currency is { Length: 3 } currency
                && currency.All(character => character is >= 'A' and <= 'Z')
                ? new CopilotEvidence(CopilotEntityType.Transaction, transaction.Id, transaction.Amount,
                    currency, transaction.TransactionDateUtc) : null;
        }
        catch (FraudAnalysisException) { return null; }
    }
}
