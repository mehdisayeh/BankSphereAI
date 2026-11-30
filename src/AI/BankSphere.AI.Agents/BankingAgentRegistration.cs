using System.Diagnostics;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace BankSphere.AI.Agents;

public interface IBankingSupportTool
{
    string Name { get; }
    string Description { get; }
    string Policy { get; }
    Task<string> InvokeAsync(CancellationToken cancellationToken);
}

public static class BankingAgentRegistration
{
    public const string BankingSupportAgent = "BankingSupportAgent";

    public static IServiceCollection AddBankingSupportAgent<TChatClient>(this IServiceCollection services)
        where TChatClient : class, IChatClient
    {
        services.AddScoped<IBankingSupportTool, SupportChannelsTool>();
        services.AddKeyedScoped<AIAgent>(BankingSupportAgent, (provider, _) =>
        {
            var tools = provider.GetServices<IBankingSupportTool>()
                .Select(tool => RegisterTool(provider, tool)).ToArray();
            return new ChatClientAgent(provider.GetRequiredService<TChatClient>(), new ChatClientAgentOptions
            {
                Name = BankingSupportAgent,
                ChatOptions = new ChatOptions { Instructions = BankingSupportInstructions.Text, Tools = tools }
            });
        });
        return services;
    }

    private static AIFunction RegisterTool(IServiceProvider services, IBankingSupportTool tool)
    {
        var authorization = services.GetRequiredService<IAuthorizationService>();
        var http = services.GetRequiredService<IHttpContextAccessor>();
        return AIFunctionFactory.Create(async (CancellationToken token) =>
        {
            using var activity = BankingAiTelemetry.Source.StartActivity("banking.ai.tool");
            activity?.SetTag("banking.ai.tool", tool.Name);
            var started = Stopwatch.GetTimestamp();
            var outcome = "denied";
            try
            {
                token.ThrowIfCancellationRequested();
                var user = http.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(tool.Policy)
                    || !(await authorization.AuthorizeAsync(user, resource: null, tool.Policy)).Succeeded)
                    return "This tool is unavailable to the caller.";

                outcome = "failed";
                token.ThrowIfCancellationRequested();
                var result = await tool.InvokeAsync(token);
                outcome = "completed";
                return result;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                outcome = "failed";
                return "This tool could not complete.";
            }
            finally
            {
                BankingAiTelemetry.ToolDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds,
                    new KeyValuePair<string, object?>("tool", tool.Name), new KeyValuePair<string, object?>("outcome", outcome));
                activity?.SetTag("banking.ai.outcome", outcome);
            }
        }, tool.Name, tool.Description);
    }

    private sealed class SupportChannelsTool : IBankingSupportTool
    {
        public string Name => "get_support_guidance";
        public string Description => "Get general guidance for contacting authorized banking support.";
        public string Policy => "banking-reader";

        public Task<string> InvokeAsync(CancellationToken cancellationToken) =>
            Task.FromResult("Use the verified support channels in the bank's official website or mobile app. For suspected fraud, contact the bank promptly.");
    }
}
