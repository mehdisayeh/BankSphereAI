using Azure.AI.OpenAI;
using Azure.Core;
using Azure.Identity;
using BankSphere.AI.Agents;
using BankSphere.AI.Application;
using BankSphere.AI.Domain;
using BankSphere.AI.Orchestration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.ClientModel.Primitives;

namespace BankSphere.AI.Infrastructure;

public static class BankingAiRegistration
{
    public static void AddBankingAi(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<BankingAiOptions>().BindConfiguration("BankingAi")
            .Validate(options => options.IsValid(), "Invalid BankingAi provider, pricing or execution limits.")
            .ValidateOnStart();
        builder.Services.TryAddSingleton<IChatClient>(services =>
        {
            var settings = services.GetRequiredService<IOptions<BankingAiOptions>>().Value;
            if (!settings.Configured)
                throw new ChatFailureException(ChatFailure.ProviderUnavailable);

            TokenCredential credential = builder.Environment.IsDevelopment()
                ? new AzureCliCredential()
                : new ManagedIdentityCredential(string.IsNullOrWhiteSpace(settings.ManagedIdentityClientId)
                    ? ManagedIdentityId.SystemAssigned
                    : ManagedIdentityId.FromUserAssignedClientId(settings.ManagedIdentityClientId));
            var client = new AzureOpenAIClient(new Uri(settings.Endpoint!), credential, new AzureOpenAIClientOptions
            {
                NetworkTimeout = settings.Timeout,
                RetryPolicy = new ClientRetryPolicy(settings.MaxRetries),
                ClientLoggingOptions = new ClientLoggingOptions { EnableLogging = false, EnableMessageContentLogging = false },
                EnableDistributedTracing = false
            });
            return client.GetChatClient(settings.Deployment!).AsIChatClient();
        });
        builder.Services.AddScoped<BudgetedChatClient>();
        builder.Services.AddBankingSupportAgent<BudgetedChatClient>();
        builder.Services.AddScoped<IBankingSupportChat, BankingSupportChat>();
        builder.Services.AddScoped<IFraudReadGateway, FraudReadGateway>();
        builder.Services.AddScoped<FraudAgentFactory>();
        builder.Services.AddScoped<IFraudAnalysisRunner, FraudAnalysisRunner>();
        builder.Services.AddSingleton<IFraudAnalysisStore, FraudAnalysisFileStore>();
        builder.Services.AddScoped<FraudInvestigationService>();
        var workflowTimeout = builder.Configuration.GetValue("BankingAi:WorkflowTimeout", TimeSpan.FromMinutes(2));
        if (workflowTimeout <= TimeSpan.Zero || workflowTimeout > TimeSpan.FromMinutes(10))
            throw new InvalidOperationException("BankingAi:WorkflowTimeout must be positive and at most ten minutes.");
        builder.Services.AddSingleton(new InvestigationWorkflowLimits(workflowTimeout));
        builder.AddPersistentAgentState();
        builder.Services.AddScoped<IInvestigationAgentRunner, InvestigationAgentRunner>();
        builder.Services.AddScoped<ConcurrentEvidenceWorkflow>();
        builder.Services.AddScoped<SequentialInvestigationWorkflow>();
        builder.Services.AddScoped<FraudInvestigationWorkflow>();
    }
}
