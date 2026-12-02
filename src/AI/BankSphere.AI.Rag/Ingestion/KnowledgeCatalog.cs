using System.Text.Json;
using BankSphere.AI.Rag.VectorStores;

namespace BankSphere.AI.Rag.Ingestion;

public sealed class KnowledgeCatalog(KnowledgeOptions options) : IDisposable
{
    private readonly string root = Path.GetFullPath(options.CatalogDirectory ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BankSphereAI", "knowledge"));
    internal SemaphoreSlim UploadGate { get; } = new(1, 1);

    public async Task<IndexedDocument?> FindAsync(string tenant, Guid id, CancellationToken token) =>
        await FindStoredAsync(tenant, id, token) is { Deleted: false } document ? document : null;

    internal async Task<IndexedDocument?> FindStoredAsync(string tenant, Guid id, CancellationToken token)
    {
        try
        {
            await using var file = new FileStream(PathFor(tenant, id), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, useAsync: true);
            var document = await JsonSerializer.DeserializeAsync<IndexedDocument>(file, JsonSerializerOptions.Web, token);
            return document?.Status.Metadata.DocumentId == id ? document : throw Unavailable();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { throw Unavailable(); }
    }

    public async Task<IReadOnlyList<IndexedDocument>> ListAsync(string tenant, CancellationToken token) =>
        (await ListStoredAsync(tenant, token)).Where(document => !document.Deleted).ToArray();

    internal async Task<IReadOnlyList<IndexedDocument>> ListStoredAsync(string tenant, CancellationToken token)
    {
        var directory = TenantDirectory(tenant);
        var documents = new List<IndexedDocument>();
        try
        {
            if (!Directory.Exists(directory))
                return documents;
            foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
            {
                token.ThrowIfCancellationRequested();
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)
                    && await FindStoredAsync(tenant, id, token) is { } document)
                    documents.Add(document);
            }
            return documents;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Unavailable(); }
    }

    internal async Task SaveAsync(string tenant, IndexedDocument document, CancellationToken token)
    {
        var directory = TenantDirectory(tenant);
        var temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(file, document, JsonSerializerOptions.Web, token);
                await file.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, PathFor(tenant, document.Status.Metadata.DocumentId), overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Unavailable(); }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal async Task<FileStream> AcquireWriteLeaseAsync(string tenant, CancellationToken token)
    {
        var directory = TenantDirectory(tenant);
        try { Directory.CreateDirectory(directory); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Unavailable(); }
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(Path.Combine(directory, "writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33 or 11)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), token);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Unavailable(); }
        }
    }

    private string PathFor(string tenant, Guid id) => Path.Combine(TenantDirectory(tenant), $"{id:N}.json");
    private string TenantDirectory(string tenant) => KnowledgeAccess.ValidTenant(tenant) ? Path.Combine(root, tenant)
        : throw new KnowledgeException(403, "knowledge.tenant_required");

    private static KnowledgeException Unavailable() => new(503, "knowledge.catalog_unavailable");
    public void Dispose() => UploadGate.Dispose();
}
