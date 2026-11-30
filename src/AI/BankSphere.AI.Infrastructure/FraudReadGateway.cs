using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BankSphere.AI.Application;

namespace BankSphere.AI.Infrastructure;

public sealed class FraudReadGateway(IHttpClientFactory clients) : IFraudReadGateway
{
    public const string TransactionsClient = "fraud-transactions";
    public const string CustomersClient = "fraud-customers";
    public const string CasesClient = "fraud-cases";
    // Scoped to one caller and request. The model receives the same observations the validator uses.
    private readonly ConcurrentDictionary<string, object> observations = new(StringComparer.Ordinal);

    public Task<FraudTransaction> GetTransactionDetailsAsync(Guid transactionId, CancellationToken cancellationToken) =>
        GetAsync<FraudTransaction>(TransactionsClient, $"/transactions/{transactionId:D}", cancellationToken);

    public Task<FraudHistory> GetCustomerTransactionHistoryAsync(Guid transactionId, CancellationToken cancellationToken) =>
        GetAsync<FraudHistory>(TransactionsClient, $"/transactions/{transactionId:D}/fraud-history", cancellationToken);

    public Task<FraudCustomerRisk> GetCustomerRiskProfileAsync(Guid customerId, CancellationToken cancellationToken) =>
        GetAsync<FraudCustomerRisk>(CustomersClient, $"/customers/{customerId:D}/fraud-risk", cancellationToken);

    public Task<FraudCaseEvidence> GetFraudCaseEvidenceAsync(Guid caseId, CancellationToken cancellationToken) =>
        GetAsync<FraudCaseEvidence>(CasesClient, $"/investigations/{caseId:D}/analysis-evidence", cancellationToken);

    private async Task<T> GetAsync<T>(string name, string path, CancellationToken cancellationToken) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (observations.TryGetValue(path, out var saved))
            return (T)saved;

        using var client = clients.CreateClient(name);
        try
        {
            using var response = await client.GetAsync(path, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new FraudAnalysisException(FraudAnalysisFailure.Forbidden);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new FraudAnalysisException(FraudAnalysisFailure.Missing);
            if (!response.IsSuccessStatusCode)
                throw new FraudAnalysisException(FraudAnalysisFailure.SourceUnavailable);
            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
            observations.TryAdd(path, value);
            return value;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && error is HttpRequestException or OperationCanceledException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.SourceUnavailable);
        }
        catch (JsonException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
        }
    }
}
