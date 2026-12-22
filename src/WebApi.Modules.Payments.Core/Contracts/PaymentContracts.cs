namespace soft.square.net.WebApi.Modules.Payments.Core.Contracts;

/// <summary>
/// What another module sends to ask for a payment. The Payments module does not own the catalog: the asking module names
/// what is being bought (<see cref="Source"/>, <see cref="Lines"/>) and fulfils the order when it hears
/// <see cref="PaymentEvents.IntentPaid"/>; it never trusts the browser's return from the provider.
/// Amounts are integers in minor units (piasters, cents). No personal data in <see cref="Metadata"/>.
/// </summary>
public sealed record PaymentRequest(
    PaymentSource Source,
    string Currency,
    IReadOnlyList<PaymentLineRequest> Lines,
    string IdempotencyKey,
    string? DescriptionAr = null,
    string? DescriptionEn = null,
    string? PayerRef = null,
    DateTimeOffset? ExpiresAt = null,
    string? Metadata = null,
    string? UnitPath = null);

/// <summary>The thing being paid for, in the asking module's own words: <c>realestate</c>, <c>deposit</c>, <c>listing-42</c>.</summary>
public sealed record PaymentSource(string Module, string Kind, string Id);

/// <summary>One line of the order. <see cref="TaxRateBasisPoints"/>: 1400 is 14.00 %.</summary>
public sealed record PaymentLineRequest(string Ref, string Name, int Quantity, long UnitPriceMinor, int TaxRateBasisPoints = 0);

/// <summary>Integration events the module publishes (through the outbox, after the change committed).</summary>
public static class PaymentEvents
{
    public const string IntentPaid = "payments.intent-paid.v1";
    public const string IntentFailed = "payments.intent-failed.v1";
    public const string IntentExpired = "payments.intent-expired.v1";
    public const string RefundCompleted = "payments.refund-completed.v1";
    /// <summary>A refund was asked for and waits for an approver (an approval workflow can listen to this).</summary>
    public const string RefundRequested = "payments.refund-requested.v1";

    public static IReadOnlyList<string> All { get; } = [IntentPaid, IntentFailed, IntentExpired, RefundCompleted, RefundRequested];
}

/// <summary>Data of <see cref="PaymentEvents.IntentPaid"/> and the other intent events. No card data, no payer details.</summary>
public sealed record IntentEventData(string IntentId, PaymentSource Source, long TotalMinor, string Currency, string? ReceiptNumber, DateTimeOffset At);

/// <summary>Data of <see cref="PaymentEvents.RefundRequested"/>.</summary>
public sealed record RefundRequestedData(string IntentId, int RefundId, PaymentSource Source, long AmountMinor, string Currency, string RequestedBy, DateTimeOffset At);

/// <summary>Data of <see cref="PaymentEvents.RefundCompleted"/>.</summary>
public sealed record RefundEventData(string IntentId, PaymentSource Source, long AmountMinor, long RefundedTotalMinor, string Currency, DateTimeOffset At);
