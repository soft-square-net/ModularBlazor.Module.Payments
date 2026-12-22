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

    Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct);

    WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret);

    Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct);
}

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

public sealed record RefundRequest(string ProviderPaymentRef, long AmountMinor, string Currency, string IdempotencyKey, string Reason);

public sealed record RefundOutcome(bool Completed, string? ProviderRef = null, string? Code = null);
