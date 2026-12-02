using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using Microsoft.AspNetCore.Http.Features;

namespace BankSphere.AI.Api;

internal static class ChatEndpoints
{
    public static void MapBankingChat(this WebApplication app)
    {
        var chat = app.MapGroup("/api/ai/chat").RequireAuthorization("banking-reader");
        chat.MapPost("", ChatAsync);
        chat.MapPost("/stream", StreamAsync).Produces(StatusCodes.Status200OK, contentType: "text/event-stream");
    }

    private static async Task<IResult> ChatAsync(ChatRequest request, IBankingSupportChat chat, HttpContext context)
    {
        try
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await chat.RunAsync(request.Message ?? "", context.RequestAborted));
        }
        catch (ChatFailureException exception)
        {
            return Problem(exception.Failure, context);
        }
    }

    private static async Task StreamAsync(ChatRequest request, IBankingSupportChat chat, HttpContext context)
    {
        var token = context.RequestAborted;
        try
        {
            context.Response.Headers.CacheControl = "no-store";
            await using var stream = chat.StreamAsync(request.Message ?? "", token).GetAsyncEnumerator(token);
            var available = await stream.MoveNextAsync();
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers["X-Accel-Buffering"] = "no";
            while (available)
            {
                await SendAsync(context, "delta", new ChatStreamDelta(stream.Current), token);
                available = await stream.MoveNextAsync();
            }
            await SendAsync(context, "done", new { }, token);
        }
        catch (ChatFailureException exception) when (!token.IsCancellationRequested)
        {
            if (!context.Response.HasStarted)
                await Problem(exception.Failure, context).ExecuteAsync(context);
            else
                await SendAsync(context, "error", new ChatError(Error(exception.Failure).Code, context.TraceIdentifier), token);
        }
    }

    internal static async Task SendAsync<T>(HttpContext context, string eventName, T data, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(data, JsonSerializerOptions.Web);
        await context.Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", token);
        await context.Response.Body.FlushAsync(token);
    }

    internal static IResult Problem(ChatFailure failure, HttpContext context)
    {
        var (status, code) = Error(failure);
        return Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier
        });
    }

    private static (int Status, string Code) Error(ChatFailure failure) => failure switch
    {
        ChatFailure.InvalidMessage => (400, "ai.invalid_message"),
        ChatFailure.BudgetExceeded => (422, "ai.budget_exceeded"),
        ChatFailure.ProviderThrottled => (429, "ai.rate_limited"),
        ChatFailure.TimedOut => (504, "ai.timeout"),
        ChatFailure.InvalidProviderResponse => (502, "ai.invalid_provider_response"),
        _ => (503, "ai.unavailable")
    };
}
