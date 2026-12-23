using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web.Payments;

/// <summary>What the platform's guards read of a refund, in the current tenant. The refund's id is the record id.</summary>
public sealed class PaymentsWorkflowRecords(PaymentsDbContext db) : IWorkflowCommandRecords
{
    public async Task<WorkflowRecordState?> FindRecordAsync(RunRecordRef record, CancellationToken ct)
    {
        if (!int.TryParse(record.Id, out var refundId)) return null;
        var found = await FindAsync(refundId, ct);
        return found is { Intent.UnitPath: not null } && PaymentsWorkflowNames.NearestFirst(found.Value.Intent.UnitPath) is [var area, ..]
            ? new WorkflowRecordState(found.Value.Refund.WorkflowRunId, area, PaymentsWorkflowNames.NearestFirst(found.Value.Intent.UnitPath))
            : null;
    }

    public async Task<AppliedWorkflowCommand?> FindAppliedAsync(string commandId, CancellationToken ct) =>
        await db.WorkflowCommands.AsNoTracking().SingleOrDefaultAsync(c => c.CommandId == commandId, ct) is { } applied
            ? new AppliedWorkflowCommand(applied.RequestHash,
                JsonSerializer.Deserialize<WorkflowCommandResponse>(applied.Response, JsonSerializerOptions.Web)!)
            : null;

    internal async Task<(Core.PaymentAggregate.PaymentIntent Intent, Core.PaymentAggregate.Refund Refund)?> FindAsync(int refundId, CancellationToken ct)
    {
        var intent = await db.Intents.Include(i => i.Refunds).Include(i => i.Attempts)
            .FirstOrDefaultAsync(i => i.Refunds.Any(r => r.Id == refundId), ct);
        return intent?.Refunds.FirstOrDefault(r => r.Id == refundId) is { } refund ? (intent, refund) : null;
    }
}

/// <summary>
/// The module's side of the workflow contract. The platform's guards make the shared checks first (who calls, the command id,
/// the record's run and area, the person who decided); what is left here is the module's own data and rules. Layering note:
/// these routes use the module's DbContext directly, as the platform's Leave sample does, because the guards need the stored
/// run id and command ids; the refund itself is still decided by the same use cases the page uses.
/// </summary>
public static class PaymentsWorkflow
{
    public static async Task<IResult> DecideAsync(string action, string id, WorkflowCommandEnvelope? command, WorkflowCommandGuard guard,
        PaymentsWorkflowRecords records, PaymentsDbContext db, ISender sender, TimeProvider clock, CancellationToken ct)
    {
        var check = await guard.CheckAsync(PaymentsModule.Declared, new(action, 1, id, command), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        if (check.Replay is { } replay) return Results.Ok(replay);
        var accepted = check.Accepted!;
        var envelope = accepted.Command;
        if (!int.TryParse(accepted.Record.Id, out var refundId) || await records.FindAsync(refundId, ct) is not { } found)
            return WorkflowRefusal.NotConfirmed.ToResult();
        var (intent, refund) = found;

        // The guard checked the person's permission in the payment's unit. That nobody decides their own refund is this module's rule.
        var decider = envelope.Decision!.UserId;
        if (string.Equals(refund.RequestedBy, decider, StringComparison.OrdinalIgnoreCase))
            return new WorkflowRefusal(StatusCodes.Status403Forbidden, WorkflowRefusal.Decision, "Nobody decides their own refund request.").ToResult();
        if (refund.State != Core.PaymentAggregate.RefundState.Requested || envelope.ExpectedVersion != 1)
            return Results.Problem($"The refund is {refund.State}.", statusCode: StatusCodes.Status409Conflict);

        var approve = action == PaymentsWorkflowNames.ApproveAction;
        var note = envelope.Input is { ValueKind: JsonValueKind.Object } input && input.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        var done = approve
            ? await sender.Send(new ApproveRefundCommand(intent.PublicId, refundId, decider), ct)
            : await sender.Send(new RejectRefundCommand(intent.PublicId, refundId, note, decider), ct);
        // The provider did not answer: nothing is recorded, the engine tries again and the same refund key is used.
        if (done.Status == Ardalis.Result.ResultStatus.Unavailable) return Results.Problem(done.Errors.FirstOrDefault(), statusCode: StatusCodes.Status503ServiceUnavailable);
        if (!done.IsSuccess) return Results.Problem(string.Join(' ', done.Errors), statusCode: done.Status == Ardalis.Result.ResultStatus.NotFound ? 404 : 409);

        var response = new WorkflowCommandResponse(approve ? "approved" : "rejected", 1);
        db.WorkflowCommands.Add(Core.PaymentAggregate.WorkflowCommandRecord.Applied(envelope.CommandId, accepted.RequestHash,
            JsonSerializer.Serialize(response, JsonSerializerOptions.Web), clock.GetUtcNow()));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await records.FindAppliedAsync(envelope.CommandId, ct) is { } already && already.RequestHash == accepted.RequestHash)
                return Results.Ok(already.Response with { Replayed = true });
            return Results.Problem("The refund changed meanwhile.", statusCode: StatusCodes.Status409Conflict);
        }
        return Results.Ok(response);
    }

    /// <summary>
    /// The approvers route of <c>approve</c>: whoever holds the approve permission in the payment's unit or any unit above it,
    /// nearest first, never the person who asked for the refund. The engine applies the rule; the answer grants nothing.
    /// </summary>
    public static async Task<IResult> ApproversAsync(string id, WorkflowApproversRequest? asked, WorkflowApproversGuard guard,
        PaymentsWorkflowRecords records, CancellationToken ct)
    {
        var check = await guard.CheckAsync(PaymentsModule.Declared, new(PaymentsWorkflowNames.ApproveAction, 1, id, asked), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        var accepted = check.Accepted!;
        if (!int.TryParse(accepted.Record.Id, out var refundId) || await records.FindAsync(refundId, ct) is not { } found)
            return WorkflowRefusal.NotConfirmed.ToResult();
        return Results.Ok(accepted.Answer(
            [.. PaymentsWorkflowNames.NearestFirst(found.Intent.UnitPath).Select(scope => (IReadOnlyList<string>)[scope])],
            null, [found.Refund.RequestedBy]));
    }

    /// <summary>The confirm route of the start event <c>requested</c>: the engine asks it, and the module answers only for what it raised.</summary>
    public static async Task<IResult> ConfirmAsync(string happening, string id, WorkflowEventConfirmRequest? asked, WorkflowEventGuard guard,
        PaymentsWorkflowRecords records, PaymentsDbContext db, CancellationToken ct)
    {
        var check = await guard.CheckAsync(PaymentsModule.Declared, new(happening, 1, id, asked), records, ct);
        if (check.Refusal is { } refusal) return refusal.ToResult();
        var accepted = check.Accepted!;
        if (!int.TryParse(accepted.Record.Id, out var refundId) || await records.FindAsync(refundId, ct) is not { } found)
            return WorkflowRefusal.NotConfirmed.ToResult();

        var occurrence = await db.WorkflowOccurrences.SingleOrDefaultAsync(o => o.PublicId == accepted.Request.Occurrence, ct);
        if (occurrence is null || occurrence.RefundId != refundId || occurrence.Event != happening) return WorkflowRefusal.NotConfirmed.ToResult();
        var (intent, refund) = found;

        if (occurrence.RunId is null)
        {
            // Decided before any workflow asked: nothing is left to start.
            if (refund.State != Core.PaymentAggregate.RefundState.Requested) return WorkflowRefusal.NotConfirmed.ToResult();
            occurrence.RunId = accepted.Request.RunId;
            refund.AttachRun(accepted.Request.RunId);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                // Someone else's id came first: answer what is stored, or ask to be asked again.
                db.ChangeTracker.Clear();
                occurrence = await db.WorkflowOccurrences.AsNoTracking().SingleAsync(o => o.PublicId == accepted.Request.Occurrence, ct);
                if (occurrence.RunId is null) return Results.Problem("The refund changed meanwhile.", statusCode: StatusCodes.Status409Conflict);
            }
        }
        var payload = JsonSerializer.SerializeToElement(new { version = 1 });
        return Results.Ok(new WorkflowEventConfirmation(occurrence.RunId!, accepted.Record.ToString(),
            PaymentsWorkflowNames.NearestFirst(intent.UnitPath)[0], PaymentsWorkflowNames.Definition, payload));
    }
}
