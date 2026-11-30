using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using BankSphere.AI.Agents;
using BankSphere.AI.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace BankSphere.AI.Infrastructure;

internal sealed class BudgetedChatClient(IChatClient provider, IOptions<BankingAiOptions> configuration, int? modelCallLimit = null) : IChatClient
{
    private readonly BankingAiOptions settings = configuration.Value;
    private long reservedInput;
    private long reservedOutput;
    private int calls;
    internal string? ModelVersion { get; private set; }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options,
        CancellationToken cancellationToken)
    {
        var batch = messages.ToArray();
        var bounded = Reserve(batch, options, cancellationToken);
        try
        {
            var response = await provider.GetResponseAsync(batch, bounded, cancellationToken);
            ModelVersion = response.ModelId;
            RecordUsage(response.Usage);
            return response;
        }
        catch (Exception error) when (error is not ChatFailureException && !cancellationToken.IsCancellationRequested)
        {
            throw ProviderFailure(error);
        }
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var batch = messages.ToArray();
        var bounded = Reserve(batch, options, cancellationToken);
        await using var stream = provider.GetStreamingResponseAsync(batch, bounded, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (await MoveNextAsync(stream, cancellationToken))
        {
            foreach (var usage in stream.Current.Contents.OfType<UsageContent>())
                RecordUsage(usage.Details);
            yield return stream.Current;
        }
    }

    private static async ValueTask<bool> MoveNextAsync(IAsyncEnumerator<ChatResponseUpdate> stream, CancellationToken token)
    {
        try { return await stream.MoveNextAsync(); }
        catch (Exception error) when (error is not ChatFailureException && !token.IsCancellationRequested)
        {
            throw ProviderFailure(error);
        }
    }

    private ChatOptions Reserve(IReadOnlyList<ChatMessage> batch, ChatOptions? requested, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var bounded = requested?.Clone() ?? new ChatOptions();
        var attempts = settings.MaxRetries + 1;
        // Reserve using UTF-8 bytes as a conservative proxy for text tokens, plus framing headroom.
        var input = 512L + Encoding.UTF8.GetByteCount(bounded.Instructions ?? "");
        foreach (var message in batch)
        {
            input += 64;
            foreach (var content in message.Contents)
            {
                input += content switch
                {
                    TextContent text => Encoding.UTF8.GetByteCount(text.Text),
                    FunctionCallContent call => 64L + Encoding.UTF8.GetByteCount(call.Name)
                        + JsonSerializer.SerializeToUtf8Bytes(call.Arguments).Length,
                    FunctionResultContent result => 64L + JsonSerializer.SerializeToUtf8Bytes(result.Result).Length,
                    _ => throw new ChatFailureException(ChatFailure.InvalidProviderResponse)
                };
            }
        }
        foreach (var tool in bounded.Tools ?? [])
        {
            if (tool is not AIFunction function)
                throw new ChatFailureException(ChatFailure.InvalidProviderResponse);
            input += 128L + Encoding.UTF8.GetByteCount(function.Name) + Encoding.UTF8.GetByteCount(function.Description)
                + Encoding.UTF8.GetByteCount(function.JsonSchema.GetRawText());
        }
        if (bounded.ResponseFormat is ChatResponseFormatJson { Schema: { } schema })
            input += 128L + Encoding.UTF8.GetByteCount(schema.GetRawText());

        var output = Math.Min(Math.Min(bounded.MaxOutputTokens ?? int.MaxValue, settings.MaxOutputTokensPerCall),
            (settings.MaxOutputTokensPerRun - reservedOutput) / attempts);
        var totalInput = reservedInput + input * attempts;
        var totalOutput = reservedOutput + output * attempts;
        var cost = (totalInput * settings.InputUsdPerMillionTokens + totalOutput * settings.OutputUsdPerMillionTokens) / 1000000m;
        if (calls >= (modelCallLimit ?? settings.MaxModelCalls) || output <= 0 || totalInput > settings.MaxInputTokensPerRun || cost > settings.MaxUsdPerRun)
            throw new ChatFailureException(ChatFailure.BudgetExceeded);

        calls++;
        reservedInput = totalInput;
        reservedOutput = totalOutput;
        bounded.MaxOutputTokens = (int)output;
        return bounded;
    }

    private static ChatFailureException ProviderFailure(Exception error) => new(
        error is ClientResultException { Status: 429 } ? ChatFailure.ProviderThrottled : ChatFailure.ProviderUnavailable);

    private void RecordUsage(UsageDetails? usage)
    {
        var deployment = new KeyValuePair<string, object?>("deployment", settings.Deployment);
        if (usage?.InputTokenCount is > 0 and var input)
            BankingAiTelemetry.Tokens.Add(input, deployment, new KeyValuePair<string, object?>("direction", "input"));
        if (usage?.OutputTokenCount is > 0 and var output)
            BankingAiTelemetry.Tokens.Add(output, deployment, new KeyValuePair<string, object?>("direction", "output"));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { } // The DI container owns the provider.
}
