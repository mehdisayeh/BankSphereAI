using BankSphere.ServiceDefaults;
using BankSphere.Compliance.Application;
using BankSphere.Security;

namespace BankSphere.Compliance.Api.Endpoints;

public static class OperationalWorkflowEndpoints
{
    public static void MapOperationalWorkflow(this RouteGroupBuilder group)
    {
        group.MapPost("/compliance-cases/{id:guid}/review-start",
            async (Guid id, BeginComplianceReview command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(BeginComplianceReview.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<BeginComplianceReview>();
        group.MapPost("/compliance-cases/{id:guid}/evidence-requests",
            async (Guid id, RequestComplianceEvidence command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RequestComplianceEvidence.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<RequestComplianceEvidence>();
        group.MapPost("/compliance-cases/{id:guid}/screenings",
            async (Guid id, RecordComplianceScreening command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordComplianceScreening.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<RecordComplianceScreening>();
        group.MapPost("/compliance-cases/{id:guid}/kyc-reviews",
            async (Guid id, RecordKycReview command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordKycReview.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<RecordKycReview>();
        group.MapPost("/compliance-cases/{id:guid}/due-diligence",
            async (Guid id, RecordComplianceDueDiligence command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordComplianceDueDiligence.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<RecordComplianceDueDiligence>();
        group.MapPost("/compliance-cases/{id:guid}/documents",
            async (Guid id, AttachComplianceDocument command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(AttachComplianceDocument.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<AttachComplianceDocument>();
        group.MapPost("/compliance-cases/{id:guid}/risk-assessments",
            async (Guid id, AssessComplianceRisk command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(AssessComplianceRisk.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<AssessComplianceRisk>();
        group.MapPost("/compliance-cases/{id:guid}/decisions",
            async (Guid id, RecordComplianceDecision command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(RecordComplianceDecision.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<RecordComplianceDecision>();
        group.MapPost("/compliance-cases/{id:guid}/closure",
            async (Guid id, CloseComplianceReview command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(CloseComplianceReview.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.ComplianceCases)
            .ReconcileBankingMutation<CloseComplianceReview>();
    }
}
