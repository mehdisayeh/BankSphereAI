using System.Security.Claims;
using System.ClientModel.Primitives;
using Azure.AI.OpenAI;
using Azure.Core;
using Azure.Identity;
using BankSphere.AI.Rag;
using BankSphere.AI.Rag.Embeddings;
using BankSphere.AI.Rag.Generation;
using BankSphere.AI.Rag.Ingestion;
using BankSphere.AI.Rag.Retrieval;
using BankSphere.AI.Rag.VectorStores;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Qdrant.Client;

namespace BankSphere.AI.Infrastructure;

public static class KnowledgeRegistration
{
    public static void AddPolicyKnowledge(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<KnowledgeOptions>().BindConfiguration("BankingAi:Knowledge")
            .Validate(options => options.IsValid(), "Invalid policy knowledge configuration.").ValidateOnStart();
        builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<KnowledgeOptions>>().Value);
        builder.Services.AddSingleton<KnowledgeCatalog>();
        builder.Services.TryAddSingleton<IKnowledgeVectorStore>(sp => new QdrantPolicyVectorStore(
            () => sp.GetService<QdrantClient>() ?? throw new KnowledgeException(503, "knowledge.index_unavailable"),
            sp.GetRequiredService<KnowledgeOptions>()));
        builder.Services.TryAddSingleton<IPolicyEmbeddingProvider>(sp => new AzurePolicyEmbeddings(() =>
        {
            var ai = sp.GetRequiredService<IOptions<BankingAiOptions>>().Value;
            var settings = sp.GetRequiredService<KnowledgeOptions>();
            if (!Uri.TryCreate(ai.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrWhiteSpace(settings.EmbeddingDeployment))
                throw new KnowledgeException(503, "knowledge.embeddings_unavailable");
            TokenCredential credential = builder.Environment.IsDevelopment()
                ? new AzureCliCredential()
                : new ManagedIdentityCredential(string.IsNullOrWhiteSpace(ai.ManagedIdentityClientId)
                    ? ManagedIdentityId.SystemAssigned : ManagedIdentityId.FromUserAssignedClientId(ai.ManagedIdentityClientId));
            return new AzureOpenAIClient(endpoint, credential, new AzureOpenAIClientOptions
            {
                NetworkTimeout = settings.Timeout,
                RetryPolicy = new ClientRetryPolicy(ai.MaxRetries),
                EnableDistributedTracing = false,
                ClientLoggingOptions = new ClientLoggingOptions { EnableLogging = false, EnableMessageContentLogging = false }
            }).GetEmbeddingClient(settings.EmbeddingDeployment).AsIEmbeddingGenerator(settings.Dimensions);
        }));
        builder.Services.AddScoped<KnowledgeCaller>();
        builder.Services.AddScoped<PolicyIngestion>();
        builder.Services.AddScoped<PolicyRetrieval>();
        builder.Services.AddScoped(sp => new GroundedPolicyAnswer(sp.GetRequiredService<PolicyRetrieval>(),
            sp.GetRequiredService<BudgetedChatClient>, sp.GetRequiredService<KnowledgeOptions>()));
    }
}

public sealed class KnowledgeCaller(IAuthorizationService authorization, KnowledgeOptions options)
{
    public async Task<KnowledgeAccess?> ResolveAsync(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true || user.FindFirstValue("sub") is not { } subject
            || !options.TenantBySubject.TryGetValue(subject, out var tenant))
            return null;

        var permitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var policy in new[] { "banking-reader", "banking-operator", "fraud-reviewer", "credit-officer", "compliance-officer", "simulator" })
            if ((await authorization.AuthorizeAsync(user, null, policy)).Succeeded)
                permitted.Add(policy);
        return new KnowledgeAccess(tenant, permitted);
    }
}

internal sealed class AzurePolicyEmbeddings(Func<IEmbeddingGenerator<string, Embedding<float>>> create) : IPolicyEmbeddingProvider, IDisposable
{
    // A missing deployment is a configuration error; resolve it only for requests that need embeddings.
    private readonly Lazy<IEmbeddingGenerator<string, Embedding<float>>> generator = new(create);

    public async Task<IReadOnlyList<float[]>> GenerateAsync(IReadOnlyList<string> texts, CancellationToken token)
    {
        try
        {
            var batch = await generator.Value.GenerateAsync(texts, cancellationToken: token);
            return batch.Select(embedding => embedding.Vector.ToArray()).ToArray();
        }
        catch (System.ClientModel.ClientResultException error) when (error.Status == 429)
        {
            throw new KnowledgeException(429, "knowledge.embeddings_rate_limited");
        }
        catch (Exception error) when (error is System.ClientModel.ClientResultException or AuthenticationFailedException or HttpRequestException)
        {
            throw new KnowledgeException(503, "knowledge.embeddings_unavailable");
        }
    }

    public void Dispose()
    {
        if (generator.IsValueCreated)
            generator.Value.Dispose();
    }
}
