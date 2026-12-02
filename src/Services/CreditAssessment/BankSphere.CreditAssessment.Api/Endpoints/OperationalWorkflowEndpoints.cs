using BankSphere.ServiceDefaults;
using BankSphere.CreditAssessment.Application;
using BankSphere.Security;

namespace BankSphere.CreditAssessment.Api.Endpoints;

public static class OperationalWorkflowEndpoints
{
    public static void MapOperationalWorkflow(this RouteGroupBuilder group)
    {
        group.MapPost("/credit-applications/{id:guid}/assessment-start",
            async (Guid id, BeginCreditAssessment command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(BeginCreditAssessment.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<BeginCreditAssessment>();
        group.MapPost("/credit-applications/{id:guid}/document-requests",
            async (Guid id, RequestCreditDocuments command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RequestCreditDocuments.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<RequestCreditDocuments>();
        group.MapPost("/credit-applications/{id:guid}/documents",
            async (Guid id, AttachCreditDocument command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(AttachCreditDocument.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<AttachCreditDocument>();
        group.MapPost("/credit-applications/{id:guid}/resubmission",
            async (Guid id, ResubmitCreditApplication command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(ResubmitCreditApplication.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<ResubmitCreditApplication>();
        group.MapPost("/credit-applications/{id:guid}/assessments",
            async (Guid id, RecordCreditAssessment command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordCreditAssessment.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<RecordCreditAssessment>();
        group.MapPost("/credit-applications/{id:guid}/recommendations",
            async (Guid id, RecordCreditRecommendation command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordCreditRecommendation.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<RecordCreditRecommendation>();
        group.MapPost("/credit-applications/{id:guid}/reviews",
            async (Guid id, RequestCreditReview command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RequestCreditReview.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<RequestCreditReview>();
        group.MapPost("/credit-applications/{id:guid}/decisions",
            async (Guid id, RecordCreditDecision command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordCreditDecision.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.CreditApplications)
            .ReconcileBankingMutation<RecordCreditDecision>();
        group.MapGet("/credit-applications/{id:guid}",
            async (Guid id, WorkflowQueryHandler handler, CancellationToken ct) => Results.Ok(await handler.Handle(id, ct)))
            .RequireAuthorization("credit-officer")
            .RequireBankingResource(BankingResource.CreditApplications);
    }
}
