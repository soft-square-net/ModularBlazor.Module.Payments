namespace soft.square.net.WebApi.Modules.Payments.UseCases.Providers;

/// <summary>
/// One payment provider. Adapters never see or return card data: a provider's hosted page or embedded field takes the
/// card, and tells us a token, a brand and the last four only. <see cref="VerifyWebhook"/> is pure (no I/O) so it is
/// unit tested with known signatures.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>The key a provider account uses: <c>fake</c>, <c>paymob</c>...</summary>
    string Key { get; }

    IReadOnlyList<string> Methods { get; }

    /// <summary>The currencies this provider can take; null means any the module supports.</summary>
    IReadOnlyList<string>? Currencies => null;

    Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct);

    WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret);

    /// <summary>
    /// The same check as <see cref="VerifyWebhook"/> for a provider whose signature needs a call to the provider (PayPal). The
    /// default uses the pure check. A failure to reach the provider throws (it is not a bad signature).
    /// </summary>
    ValueTask<WebhookParse> VerifyWebhookAsync(string rawBody, IReadOnlyDictionary<string, string> headers, string secret, CancellationToken ct) =>
        ValueTask.FromResult(VerifyWebhook(rawBody, headers, secret));

    /// <summary>
    /// After the payer comes back: finish or read the payment at the provider (PayPal: capture the approved order). Null when the
    /// provider has no such step. A result of kind Unknown means "not done yet".
    /// </summary>
    Task<WebhookParse?> ConfirmAsync(ConfirmRequest request, string secret, CancellationToken ct) => Task.FromResult<WebhookParse?>(null);

    Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct);

    /// <summary>
    /// The provider's own list of payments made between two times, for reconciliation. Null when the adapter cannot fetch one
    /// (the report is then imported by a person). The list must be complete for the window, or "missing at the provider" would be wrong.
    /// </summary>
    Task<IReadOnlyList<ProviderTransaction>?> ListTransactionsAsync(DateTimeOffset from, DateTimeOffset to, string secret, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ProviderTransaction>?>(null);
}

/// <summary>One line of a provider's report: our payment's provider reference, whether it is paid, the amount in minor units.</summary>
public sealed record ProviderTransaction(string ProviderRef, bool Paid, long AmountMinor, string Currency);

/// <param name="IntentId">The public id of our intent (sent as the merchant reference).</param>
/// <param name="IdempotencyKey">Unique per attempt: a retried call must not create a second payment at the provider.</param>
public sealed record AttemptRequest(string IntentId, string Method, long AmountMinor, string Currency, string IdempotencyKey, string ReturnUrl);

/// <summary>The provider created the payment. Exactly one of redirect or voucher normally applies.</summary>
public sealed record AttemptStart(string ProviderRef, string? RedirectUrl = null, string? VoucherRef = null, DateTimeOffset? VoucherExpiresAt = null);

public enum WebhookKind { Unknown, PaymentSucceeded, PaymentFailed, RefundCompleted, RefundFailed }

/// <summary>A verified provider report. <see cref="Valid"/> false means the signature did not match (everything else is empty).</summary>
public sealed record WebhookParse(bool Valid, string EventId = "", WebhookKind Kind = WebhookKind.Unknown, string ProviderRef = "",
    long AmountMinor = 0, string Currency = "", string? Code = null, string? TransactionRef = null)
{
    public static WebhookParse Invalid { get; } = new(false);
}

public sealed record ConfirmRequest(string ProviderRef, string IdempotencyKey);

public sealed record RefundRequest(string ProviderPaymentRef, long AmountMinor, string Currency, string IdempotencyKey, string Reason);

public sealed record RefundOutcome(bool Completed, string? ProviderRef = null, string? Code = null);
