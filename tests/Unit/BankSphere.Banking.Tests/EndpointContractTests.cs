using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BankSphere.Banking.Tests;

public sealed class EndpointContractTests
{
    [Theory]
    [InlineData("Customers", "GET /reference-data/customers banking-reader|GET /operations/audit/customers banking-reader|GET /operations/dashboard/customers banking-reader|POST /customers banking-operator|GET /customers banking-reader|GET /customers/{id:guid} banking-reader|PUT /customers/{id:guid}/contact banking-operator|GET /customers/{id:guid}/eligibility banking-reader|GET /customers/{id:guid}/fraud-risk banking-reader+fraud-reviewer")]
    [InlineData("Accounts", "GET /reference-data/accounts banking-reader|GET /operations/audit/accounts banking-reader|GET /operations/dashboard/accounts banking-reader|POST /accounts banking-operator|GET /accounts banking-reader|GET /accounts/{id:guid} banking-reader|GET /customers/{customerId:guid}/accounts banking-reader"
        + "|GET /accounts/{id:guid}/balance banking-reader|GET /accounts/{id:guid}/lifecycle-history banking-reader"
        + "|POST /accounts/{id:guid}/activation banking-operator|POST /accounts/{id:guid}/suspension banking-operator"
        + "|POST /accounts/{id:guid}/closure banking-operator|POST /accounts/{id:guid}/freeze compliance-officer"
        + "|POST /accounts/{id:guid}/unfreeze compliance-officer|POST /accounts/{id:guid}/restrictions compliance-officer"
        + "|POST /accounts/{id:guid}/restriction-removal compliance-officer")]
    [InlineData("Transactions", "GET /reference-data/transactions banking-reader|GET /operations/audit/transactions banking-reader|GET /operations/dashboard/transactions banking-reader|GET /operations/dashboard/monitoring banking-reader+fraud-reviewer|GET /monitoring/alerts banking-reader+fraud-reviewer|GET /monitoring/alerts/{id:guid} banking-reader+fraud-reviewer|POST /simulation/transactions simulator|GET /transactions banking-reader|GET /customers/{customerId:guid}/transactions banking-reader|GET /transactions/{id:guid} banking-reader|GET /accounts/{accountId:guid}/transactions banking-reader|GET /transactions/{id:guid}/fraud-history banking-reader+fraud-reviewer")]
    [InlineData("FraudInvestigation", "GET /reference-data/fraudinvestigation fraud-reference-data|GET /operations/audit/fraud banking-reader|GET /operations/dashboard/fraud banking-reader+fraud-reviewer|POST /investigations banking-operator|GET /investigations banking-reader|GET /transactions/{transactionId:guid}/investigations banking-reader|GET /investigations/{id:guid} banking-reader|POST /investigations/{id:guid}/reviews banking-operator|POST /investigations/{id:guid}/evidence banking-operator|POST /investigations/{id:guid}/decisions fraud-reviewer|GET /investigations/{id:guid}/analysis-evidence banking-reader+fraud-reviewer|GET /investigations/{id:guid}/mcp-evidence banking-reader+fraud-reviewer|GET /investigations/{id:guid}/analysis-status banking-reader+fraud-reviewer"
        + "|POST /investigations/{id:guid}/assignments banking-operator"
        + "|POST /investigations/{id:guid}/notes banking-operator"
        + "|POST /investigations/{id:guid}/escalation banking-operator"
        + "|POST /investigations/{id:guid}/resolution banking-operator"
        + "|POST /investigations/{id:guid}/closure banking-operator"
        + "|POST /investigations/{id:guid}/reopening banking-operator"
        + "|GET /investigations/{id:guid}/timeline banking-reader")]
    [InlineData("Compliance", "GET /reference-data/compliance compliance-officer|GET /operations/audit/compliance compliance-officer|GET /operations/dashboard/compliance compliance-officer|POST /compliance-cases compliance-officer|GET /compliance-cases/{id:guid} compliance-officer|GET /compliance-cases compliance-officer|GET /customers/{customerId:guid}/compliance-cases compliance-officer"
        + "|POST /compliance-cases/{id:guid}/review-start compliance-officer"
        + "|POST /compliance-cases/{id:guid}/evidence-requests compliance-officer"
        + "|POST /compliance-cases/{id:guid}/documents compliance-officer"
        + "|POST /compliance-cases/{id:guid}/screenings compliance-officer"
        + "|POST /compliance-cases/{id:guid}/kyc-reviews compliance-officer"
        + "|POST /compliance-cases/{id:guid}/due-diligence compliance-officer"
        + "|POST /compliance-cases/{id:guid}/risk-assessments compliance-officer"
        + "|POST /compliance-cases/{id:guid}/decisions compliance-officer"
        + "|POST /compliance-cases/{id:guid}/closure compliance-officer")]
    [InlineData("CreditAssessment", "GET /reference-data/creditassessment credit-reference-data|GET /operations/audit/credit banking-reader+credit-officer|GET /operations/dashboard/credit credit-officer|POST /credit-applications banking-operator|GET /credit-applications banking-reader|GET /customers/{customerId:guid}/credit-applications banking-reader|GET /credit-applications/{id:guid}/status banking-reader|GET /credit-applications/{id:guid}/mcp-summary banking-reader+credit-officer"
        + "|GET /credit-applications/{id:guid} credit-officer"
        + "|POST /credit-applications/{id:guid}/document-requests credit-officer"
        + "|POST /credit-applications/{id:guid}/documents banking-operator"
        + "|POST /credit-applications/{id:guid}/resubmission banking-operator"
        + "|POST /credit-applications/{id:guid}/assessment-start credit-officer"
        + "|POST /credit-applications/{id:guid}/assessments credit-officer"
        + "|POST /credit-applications/{id:guid}/recommendations credit-officer"
        + "|POST /credit-applications/{id:guid}/reviews credit-officer"
        + "|POST /credit-applications/{id:guid}/decisions credit-officer")]
    public async Task RoutesMethodsPoliciesAndHandlerRegistrationsRemainCompatible(string context, string expected)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Banking"] = "Server=localhost;Database=ContractTests;Integrated Security=true;TrustServerCertificate=true"
        });
        Action<WebApplication> map;
        switch (context)
        {
            case "Customers":
                BankSphere.Customers.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.Customers.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            case "Accounts":
                BankSphere.Accounts.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.Accounts.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            case "Transactions":
                BankSphere.Transactions.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.Transactions.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            case "FraudInvestigation":
                BankSphere.FraudInvestigation.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.FraudInvestigation.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            case "Compliance":
                BankSphere.Compliance.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.Compliance.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            case "CreditAssessment":
                BankSphere.CreditAssessment.Api.Extensions.DependencyInjection.AddBankingServices(builder);
                map = BankSphere.CreditAssessment.Api.Extensions.EndpointRegistrationExtensions.MapBankingEndpoints;
                break;
            default: throw new ArgumentException("Unknown banking context.", nameof(context));
        }

        await using var app = builder.Build();
        map(app);
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).Cast<RouteEndpoint>().ToArray();
        var actual = endpoints.Select(endpoint =>
        {
            var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).Order(StringComparer.Ordinal);
            return $"{Assert.Single(endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods)} {endpoint.RoutePattern.RawText} {string.Join("+", policies)}";
        });
        Assert.Equal(expected.Split('|').Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));

        // Resolve every registered use-case handler, including its repository and HTTP gateway dependencies.
        using var scope = app.Services.CreateScope();
        var application = $"BankSphere.{context}.Application";
        var parameters = endpoints.SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<MethodInfo>().GetParameters())
            .Select(parameter => parameter.ParameterType).Where(type => type.Namespace == application).Distinct().ToArray();
        var registeredHandlers = builder.Services.Select(service => service.ServiceType)
            .Where(type => type.Namespace == application && type.Name.EndsWith("Handler", StringComparison.Ordinal));
        var usedHandlers = parameters.Where(type => type.Name.EndsWith("Handler", StringComparison.Ordinal));
        Assert.Equal(registeredHandlers.OrderBy(type => type.Name, StringComparer.Ordinal),
            usedHandlers.OrderBy(type => type.Name, StringComparer.Ordinal));
        foreach (var dependency in parameters.Where(type => type.IsInterface || type.Name.EndsWith("Handler", StringComparison.Ordinal)))
            Assert.NotNull(scope.ServiceProvider.GetRequiredService(dependency));
    }
}
