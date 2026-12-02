using BankSphere.ServiceDefaults;
using BankSphere.FraudInvestigation.Application;
using BankSphere.Security;

namespace BankSphere.FraudInvestigation.Api.Endpoints;

public static class OperationalWorkflowEndpoints
{
    public static void MapOperationalWorkflow(this RouteGroupBuilder group)
    {
        group.MapPost("/investigations/{id:guid}/assignments",
            async (Guid id, AssignInvestigator command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(AssignInvestigator.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<AssignInvestigator>();
        group.MapPost("/investigations/{id:guid}/notes",
            async (Guid id, AddInvestigationNote command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(AddInvestigationNote.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<AddInvestigationNote>();
        group.MapPost("/investigations/{id:guid}/escalation",
            async (Guid id, EscalateInvestigation command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(EscalateInvestigation.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<EscalateInvestigation>();
        group.MapPost("/investigations/{id:guid}/resolution",
            async (Guid id, ResolveInvestigation command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(ResolveInvestigation.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<ResolveInvestigation>();
        group.MapPost("/investigations/{id:guid}/closure",
            async (Guid id, CloseInvestigation command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(CloseInvestigation.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<CloseInvestigation>();
        group.MapPost("/investigations/{id:guid}/reopening",
            async (Guid id, ReopenInvestigation command, WorkflowCommandHandler handler, HttpContext http, CancellationToken ct) =>
                Results.Ok(await handler.Handle(id, command, http.User.BankingActor(), ct)))
            .RequireAuthorization(ReopenInvestigation.RequiredPolicy)
            .RequireOperationalWrite(BankingResource.FraudCases)
            .ReconcileBankingMutation<ReopenInvestigation>();
        group.MapGet("/investigations/{id:guid}/timeline",
            async (Guid id, WorkflowQueryHandler handler, CancellationToken ct, int pageNumber = 1, int pageSize = 25) =>
                Results.Ok(await handler.Handle(id, pageNumber, pageSize, ct)))
            .RequireAuthorization("banking-reader")
            .RequireBankingResource(BankingResource.FraudCases);
    }
}
