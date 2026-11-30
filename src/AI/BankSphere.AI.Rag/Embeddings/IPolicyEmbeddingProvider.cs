namespace BankSphere.AI.Rag.Embeddings;

public interface IPolicyEmbeddingProvider
{
    Task<IReadOnlyList<float[]>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken token);
}
