namespace soft.square.net.WebApi.Modules.Payments.UseCases;

/// <summary>
/// The module's permissions, named <c>&lt;module&gt;.&lt;action&gt;</c>. A payer needs no permission: they hold the link of
/// their payment (an unguessable id) and sign in. Provider accounts are admin-grade and separate from settings.
/// </summary>
public static class PaymentsPermissions
{
    public const string Read = "payments.read";
    public const string Request = "payments.request";
    public const string RefundRequest = "payments.refund.request";
    public const string RefundApprove = "payments.refund.approve";
    public const string ProvidersManage = "payments.providers.manage";
    public const string Reconcile = "payments.reconcile";
    public const string Maintain = "payments.maintain";
    public const string PiiExport = "payments.pii.export";
    public const string PiiErase = "payments.pii.erase";
    /// <summary>For the payments workflow identity only: confirm refund events and send workflow commands.</summary>
    public const string WorkflowCommand = PaymentsWorkflowNames.Command;

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Read, "See payments, receipts and the audit trail."),
        new(Request, "Ask for a payment on behalf of the tenant (modules and staff)."),
        new(RefundRequest, "Ask for a refund of a paid payment."),
        new(RefundApprove, "Approve and send a refund to the provider."),
        new(ProvidersManage, "Connect payment providers and set their secrets."),
        new(Reconcile, "Compare a provider's report with our payments and review the differences."),
        new(Maintain, "Run housekeeping: close payments that ran out of time."),
        new(PiiExport, "Export the payments held for one payer reference."),
        new(PiiErase, "Erase one payer's personal reference from their payments (the money records stay)."),
        new(WorkflowCommand, "For the payments workflow identity only: confirm refund events and send workflow commands.") { BlockedWhileActing = true }
    ];
}
