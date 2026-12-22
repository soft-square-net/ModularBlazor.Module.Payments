using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;

/// <summary>
/// An in-process stand-in for a provider, for development and tests. It makes no network call, takes no card and holds
/// no real key: an attempt gets a made-up reference and a made-up hosted page, and the "provider" later reports by a
/// webhook signed with HMAC-SHA256 over the raw body (header <c>x-fake-signature</c>, hex) with the account's secret,
/// the same shape as the real adapters, so the whole webhook path is exercised.
/// </summary>
public sealed class FakePaymentProvider : IPaymentProvider
{
    public const string ProviderKey = "fake";
    public const string SignatureHeader = "x-fake-signature";

    public string Key => ProviderKey;

    public IReadOnlyList<string> Methods { get; } = [PaymentMethods.Card, PaymentMethods.Meeza, PaymentMethods.Fawry, PaymentMethods.PayPal, PaymentMethods.Bank];

    public Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct)
    {
        // Same request key, same reference: a retried create must not make a second payment.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(request.IdempotencyKey));
        var reference = "fake_" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
        var voucher = "9" + (BitConverter.ToUInt32(hash, 0) % 100_000_000).ToString("D8");
        var start = request.Method == PaymentMethods.Fawry
            ? new AttemptStart(reference, VoucherRef: voucher, VoucherExpiresAt: DateTimeOffset.UtcNow.AddHours(48))
            : new AttemptStart(reference, RedirectUrl: $"/pay/{request.IntentId}/fake?ref={reference}");
        return Task.FromResult(start);
    }

    public WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret)
    {
        if (!headers.TryGetValue(SignatureHeader, out var signature) || string.IsNullOrEmpty(secret)) return WebhookParse.Invalid;
        var expected = Sign(secret, rawBody);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.ToLowerInvariant())))
            return WebhookParse.Invalid;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var kind = root.GetProperty("type").GetString() switch
            {
                "payment.succeeded" => WebhookKind.PaymentSucceeded,
                "payment.failed" => WebhookKind.PaymentFailed,
                "refund.completed" => WebhookKind.RefundCompleted,
                "refund.failed" => WebhookKind.RefundFailed,
                _ => WebhookKind.Unknown
            };
            return new WebhookParse(true, root.GetProperty("eventId").GetString() ?? "", kind, root.GetProperty("providerRef").GetString() ?? "",
                root.GetProperty("amountMinor").GetInt64(), root.GetProperty("currency").GetString() ?? "",
                root.TryGetProperty("code", out var code) ? code.GetString() : null);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return WebhookParse.Invalid; // signed but malformed: treated as not usable
        }
    }

    public Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct) =>
        Task.FromResult(new RefundOutcome(true, "fakerefund_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.IdempotencyKey)))[..12].ToLowerInvariant()));

    /// <summary>The signature of a body: lowercase hex HMAC-SHA256.</summary>
    public static string Sign(string secret, string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    /// <summary>A report body the fake "provider" would send.</summary>
    public static string Body(string eventId, string type, string providerRef, long amountMinor, string currency, string? code = null) =>
        JsonSerializer.Serialize(new { eventId, type, providerRef, amountMinor, currency, code });
}
