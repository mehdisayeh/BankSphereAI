using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

public sealed record ChatRequest(string? Message);

public sealed record BankingSupportAnswer(
    [property: JsonRequired] string Answer, [property: JsonRequired] bool RequiresHumanSupport);

public sealed record ChatStreamDelta(string Text);

public sealed record ChatError(string Code, string CorrelationId);
