using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.Extensions.Configuration;

namespace BankSphere.AI.Infrastructure;

internal sealed class FraudAnalysisFileStore(IConfiguration configuration) : IFraudAnalysisStore
{
    private readonly string directory = Path.GetFullPath(configuration["BankingAi:FraudAnalysisDirectory"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BankSphereAI", "fraud-analyses"));

    public async Task<FraudAnalysisResult?> GetAsync(Guid caseId, CancellationToken cancellationToken)
    {
        try
        {
            await using var file = new FileStream(PathFor(caseId), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<FraudAnalysisResult>(file, JsonSerializerOptions.Web, cancellationToken)
                ?? throw new FraudAnalysisException(FraudAnalysisFailure.StorageUnavailable);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.StorageUnavailable);
        }
    }

    public async Task SaveAsync(FraudAnalysisResult analysis, CancellationToken cancellationToken)
    {
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(file, analysis, JsonSerializerOptions.Web, cancellationToken);
                await file.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, PathFor(analysis.CaseId), overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.StorageUnavailable);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private string PathFor(Guid caseId) => Path.Combine(directory, $"{caseId:N}.json");
}
