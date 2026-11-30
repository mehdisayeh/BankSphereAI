using System.Text.Json;
using BankSphere.AI.Application;
using Microsoft.Extensions.Configuration;

namespace BankSphere.AI.Infrastructure;

public sealed class WorkflowCheckpointRepository(IConfiguration configuration) : IWorkflowCheckpointRepository, IDisposable
{
    private readonly string directory = Path.GetFullPath(configuration["BankingAi:WorkflowCheckpointDirectory"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BankSphereAI", "workflows"));
    private readonly SemaphoreSlim writeGate = new(1, 1);

    public async Task<WorkflowCheckpoint?> GetAsync(Guid caseId, CancellationToken cancellationToken)
    {
        try
        {
            await using var file = new FileStream(PathFor(caseId), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, useAsync: true);
            var checkpoint = await JsonSerializer.DeserializeAsync<WorkflowCheckpoint>(file, JsonSerializerOptions.Web, cancellationToken);
            if (checkpoint?.Status.CaseId != caseId)
                throw new InvestigationWorkflowException(503, "workflow.checkpoint_unavailable");
            return checkpoint;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InvestigationWorkflowException(503, "workflow.checkpoint_unavailable");
        }
    }

    public async Task<bool> TrySaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken cancellationToken)
    {
        await writeGate.WaitAsync(cancellationToken);
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            var current = await GetAsync(checkpoint.Status.CaseId, cancellationToken);
            if (current?.Status.Revision != expectedRevision)
                return false;
            Directory.CreateDirectory(directory);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(file, checkpoint, JsonSerializerOptions.Web, cancellationToken);
                await file.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, PathFor(checkpoint.Status.CaseId), overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvestigationWorkflowException(503, "workflow.checkpoint_unavailable");
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            writeGate.Release();
        }
    }

    private string PathFor(Guid caseId) => Path.Combine(directory, $"{caseId:N}.json");

    public void Dispose() => writeGate.Dispose();
}
