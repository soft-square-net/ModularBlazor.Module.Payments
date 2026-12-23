using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases;

/// <summary>
/// The names the module's workflow declaration uses: the domain <c>payments</c>, the record <c>refund</c> (its id is the refund's
/// id), the start event <c>requested</c> and the actions <c>approve</c> and <c>reject</c>. A refund is taken up by the engine only
/// when its payment belongs to an organization unit (<see cref="PaymentIntent.UnitPath"/>): refund approvers are asked there.
/// </summary>
public static class PaymentsWorkflowNames
{
    public const string ModuleId = "payments";
    public const string Domain = "payments";
    public const string RecordType = "refund";
    public const string Requested = "requested";
    public const string ApproveAction = "approve";
    public const string RejectAction = "reject";
    /// <summary>For the domain's workflow identity only: confirm this module's events and send it commands.</summary>
    public const string Command = "payments.workflow.command";
    /// <summary>The workflow a new refund starts: the id in <c>Workflows/refund-approval.v1.json</c>.</summary>
    public const string Definition = "refund-approval";

    public static string Record(int refundId) => new RunRecordRef(ModuleId, RecordType, refundId.ToString()).ToString();

    /// <summary>The unit scopes of a payment, nearest first (the engine's approver levels); none without a unit.</summary>
    public static IReadOnlyList<string> NearestFirst(string? unitPath) => [.. UnitPathRules.Scopes(unitPath).Reverse()];
}
