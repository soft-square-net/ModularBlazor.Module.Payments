using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Payments.Web.Payments;

/// <summary>
/// The routes the workflow engine of the domain <c>payments</c> calls (<c>/workflow/refunds/{id}/...</c>). The permission
/// <c>payments.workflow.command</c> is the first gate and belongs to the domain's workflow client only; the platform's guards
/// make the real checks. Not for people and not for other modules.
/// </summary>
public static class WorkflowEndpoints
{
    public static void Map(IEndpointRouteBuilder g)
    {
        foreach (var action in new[] { PaymentsWorkflowNames.ApproveAction, PaymentsWorkflowNames.RejectAction })
            g.MapPost($"/refunds/{{id}}/{action}", (string id, WorkflowCommandEnvelope command, WorkflowCommandGuard guard, PaymentsWorkflowRecords records,
                        PaymentsDbContext db, ISender sender, TimeProvider clock, CancellationToken ct) =>
                    PaymentsWorkflow.DecideAsync(action, id, command, guard, records, db, sender, clock, ct))
                .RequirePermission(PaymentsWorkflowNames.Command).WithName($"Payments_Workflow_{action}");

        g.MapPost("/refunds/{id}/approvers", (string id, WorkflowApproversRequest asked, WorkflowApproversGuard guard,
                    PaymentsWorkflowRecords records, CancellationToken ct) => PaymentsWorkflow.ApproversAsync(id, asked, guard, records, ct))
            .RequirePermission(PaymentsWorkflowNames.Command).WithName("Payments_Workflow_approvers");

        g.MapPost($"/refunds/{{id}}/{PaymentsWorkflowNames.Requested}", (string id, WorkflowEventConfirmRequest asked, WorkflowEventGuard guard,
                    PaymentsWorkflowRecords records, PaymentsDbContext db, CancellationToken ct) =>
                PaymentsWorkflow.ConfirmAsync(PaymentsWorkflowNames.Requested, id, asked, guard, records, db, ct))
            .RequirePermission(PaymentsWorkflowNames.Command).WithName("Payments_Workflow_requested");
    }
}
