using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using BankSphere.AI.Infrastructure;
using BankSphere.AI.Rag;
using BankSphere.AI.Rag.Generation;
using BankSphere.AI.Rag.Retrieval;
using BankSphere.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;

namespace BankSphere.AI.Api;

internal static class CopilotEndpoints
{
    internal static void MapCopilot(this WebApplication app) =>
        app.MapPost("/api/ai/copilot/stream", StreamAsync).RequireAuthorization("banking-reader")
            .Produces(200, contentType: "text/event-stream");

    private static async Task StreamAsync(CopilotRequest request, HttpContext http, IAuthorizationService authorization,
        CopilotEvidenceReader evidenceReader, KnowledgeCaller caller, GroundedPolicyAnswer answer)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.EntityType is not { } type || !Enum.IsDefined(type) || request.EntityId == Guid.Empty
            || request.Question is not { Length: >= 1 and <= 1000 })
        {
            await Results.BadRequest(new { code = "copilot.invalid_context" }).ExecuteAsync(http);
            return;
        }

        var (resource, policy, topic) = type switch
        {
            CopilotEntityType.Customer => (BankingResource.Customers, "banking-reader", "customer"),
            CopilotEntityType.Account => (BankingResource.Accounts, "banking-reader", "bank account"),
            CopilotEntityType.Transaction => (BankingResource.Transactions, "banking-reader", "transaction"),
            CopilotEntityType.FraudInvestigation => (BankingResource.FraudCases, "fraud-reviewer", "fraud investigation"),
            CopilotEntityType.CreditApplication => (BankingResource.CreditApplications, "credit-officer", "credit application"),
            CopilotEntityType.ComplianceCase => (BankingResource.ComplianceCases, "compliance-officer", "compliance case"),
            _ => throw new InvalidOperationException()
        };
        if (!EnterpriseAccess.IsHuman(http.User) || !http.HasBankingReadGrant(resource, request.EntityId) || !(await authorization.AuthorizeAsync(http.User, policy)).Succeeded)
        {
            await Results.NotFound().ExecuteAsync(http);
            return;
        }

        KnowledgeQuery query;
        try
        {
            var question = KnowledgeQueryPlanner.Plan(new KnowledgeQuery(request.Question));
            query = new KnowledgeQuery($"{question.Text} (context: {topic})");
        }
        catch (KnowledgeException)
        {
            await Results.BadRequest(new { code = "copilot.invalid_question" }).ExecuteAsync(http);
            return;
        }

        var token = http.RequestAborted;
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers["X-Accel-Buffering"] = "no";
        try
        {
            await ChatEndpoints.SendAsync(http, "status", new { stage = "checking_evidence" }, token);
            var evidence = await evidenceReader.ReadAsync(type, request.EntityId,
                id => http.HasBankingReadGrant(BankingResource.Transactions, id), token);
            if (evidence is not null)
                await ChatEndpoints.SendAsync(http, "evidence", evidence, token);
            await ChatEndpoints.SendAsync(http, "status", new { stage = "checking_policies" }, token);

            KnowledgeAnswer? grounded = null;
            var access = await caller.ResolveAsync(http.User);
            var canUsePolicies = http.User.FindFirst(EnterpriseAccess.VerifiedIdentity) is null
                || access is not null && access.Policies.Overlaps(["fraud-reviewer", "credit-officer", "compliance-officer"]);
            if (access is not null && canUsePolicies)
            {
                try { grounded = await answer.AskAsync(access, query, token); }
                catch (Exception error) when (!token.IsCancellationRequested
                    && error is KnowledgeException or ChatFailureException or OperationCanceledException) { }
            }
            if (grounded is { Supported: true })
                foreach (var citation in grounded.Citations)
                    await ChatEndpoints.SendAsync(http, "citation", citation, token);

            var result = new CopilotResult(evidence is null ? "unavailable" : "available",
                grounded is null ? "unavailable" : grounded.Supported ? "supported" : "insufficient_evidence",
                grounded?.Answer ?? "Authorized policy evidence is currently unavailable.",
                grounded is { Supported: true } ? [$"What evidence does the policy require for a {topic}?"] : []);
            await ChatEndpoints.SendAsync(http, "done", result, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
