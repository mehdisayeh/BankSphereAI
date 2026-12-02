using System.Security.Claims;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Orchestration;
using BankSphere.Security;
using Microsoft.AspNetCore.Authorization;

namespace BankSphere.AI.Api;

internal static class InvestigationWorkflowEndpoints
{
    internal static void MapInvestigationWorkflow(this WebApplication app)
    {
        var investigations = app.MapGroup("/api/investigations/{id:guid}")
            .RequireAuthorization("banking-reader", "fraud-reviewer").RequireBankingResources();
        app.MapWorkflowExecutionHistory(investigations);
        investigations.MapPost("/start", (Guid id, FraudInvestigationWorkflow workflow, HttpContext http) =>
            PersistentStateEndpoints.ExecuteAsync(http, async () =>
            {
                var state = await workflow.StartAsync(id, http.User.FindFirstValue("sub"), http.TraceIdentifier, http.RequestAborted);
                return state.State is WorkflowState.Running or WorkflowState.AwaitingApproval
                    ? Results.Accepted($"/api/investigations/{id:D}/status", state) : Results.Ok(state);
            })).RequireBankingResource(BankingResource.FraudCases, write: true);
        investigations.MapGet("/status", (Guid id, FraudInvestigationWorkflow workflow, HttpContext http) =>
            PersistentStateEndpoints.ExecuteAsync(http, async () => Results.Ok(await workflow.GetStatusAsync(id, http.RequestAborted))))
            .RequireBankingResource(BankingResource.FraudCases);
        investigations.MapGet("/report", (Guid id, FraudInvestigationWorkflow workflow, HttpContext http) =>
            PersistentStateEndpoints.ExecuteAsync(http, async () => Results.Ok(await workflow.GetReportAsync(id, http.RequestAborted))))
            .RequireBankingResource(BankingResource.FraudCases);
        investigations.MapPost("/decision", (Guid id, WorkflowApprovalRequest request, FraudInvestigationWorkflow workflow,
            IAuthorizationService authorization, HttpContext http) => PersistentStateEndpoints.ExecuteAsync(http, async () =>
            {
                if (http.RequestServices.GetService<HumanApprovalService>() is not null)
                {
                    if (request.Approve is null)
                        throw new InvestigationWorkflowException(400, "workflow.invalid_decision");
                    return Results.Ok(await PersistentStateEndpoints.DecideAsync(http, request.ExecutionId, request.Revision,
                        request.Approve.Value ? ApprovalDecision.Approve : ApprovalDecision.Reject, id));
                }
                var actor = http.User.FindFirstValue("sub") ?? "";
                if (!EnterpriseAccess.IsHuman(http.User))
                    throw new InvestigationWorkflowException(403, "approval.human_required");
                var compliance = await authorization.AuthorizeAsync(http.User, null, "compliance-officer");
                return Results.Ok(await workflow.DecideAsync(id, request, actor, compliance.Succeeded, http.RequestAborted));
            })).RequireBankingResource(BankingResource.FraudCases, write: true);
    }
}
