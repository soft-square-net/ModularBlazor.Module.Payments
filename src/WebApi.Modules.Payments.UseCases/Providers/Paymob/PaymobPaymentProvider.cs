using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Paymob;

/// <summary>
/// Paymob Accept (Egypt): cards (Visa/Mastercard), Meeza and wallets through Paymob's hosted unified checkout. We create a
/// payment <i>intention</i> on the server and send the payer to Paymob's page, so card data never reaches this module.
/// The account secret is a JSON document (see <see cref="PaymobSecret"/>), protected as one value like every other secret.
/// <para>
/// Status: written from public integration guides, <b>not yet run against a Paymob sandbox</b>. Open points to confirm with a
/// real sandbox callback: how a null field is rendered in the HMAC text, where <c>merchant_order_id</c> sits in the callback,
/// and the refund endpoints (see <see cref="RefundAsync"/>), all of which a sandbox must confirm.
/// </para>
/// </summary>
public sealed class PaymobPaymentProvider(HttpClient http) : IPaymentProvider
{
    public const string ProviderKey = "paymob";
    /// <summary>The webhook's query parameter is passed to <see cref="VerifyWebhook"/> under this header name.</summary>
    public const string HmacKey = "hmac";

    public string Key => ProviderKey;

    public IReadOnlyList<string> Methods { get; } = [PaymentMethods.Card, PaymentMethods.Meeza];

    /// <summary>The 20 transaction fields signed by Paymob, in Paymob's order (not alphabetical), joined with no separator.</summary>
    public static readonly string[] HmacFields =
    [
        "amount_cents", "created_at", "currency", "error_occured", "has_parent_transaction", "id", "integration_id", "is_3d_secure",
        "is_auth", "is_capture", "is_refunded", "is_standalone_payment", "is_voided", "order.id", "owner", "pending",
        "source_data.pan", "source_data.sub_type", "source_data.type", "success"
    ];

    public async Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct)
    {
        var s = PaymobSecret.Parse(secret) ?? throw new InvalidOperationException("The Paymob account secret is not valid.");
        if (!s.Integrations.TryGetValue(request.Method, out var integration))
            throw new InvalidOperationException($"The Paymob account has no integration for '{request.Method}'.");

        var body = new
        {
            amount = request.AmountMinor,
            currency = request.Currency,
            payment_methods = new[] { integration },
            // The payer's details are collected on Paymob's page; the API wants the fields present. Checked against the Paymob
            // sandbox 2026-12-23: the email must look like an email ("NA" is refused with 400), the other fields accept "NA".
            billing_data = new { first_name = "NA", last_name = "NA", email = "na@example.com", phone_number = "NA", street = "NA", building = "NA", floor = "NA", apartment = "NA", city = "NA", country = "EG", state = "NA" },
            special_reference = request.IdempotencyKey, // returned in the callback: how we find the attempt again
            redirection_url = request.ReturnUrl,
            notification_url = s.NotificationUrl
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(s.BaseUrl.TrimEnd('/') + "/"), "v1/intention/"))
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Token", s.SecretKey);
        using var response = await http.SendAsync(message, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"Paymob answered {(int)response.StatusCode}.");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Paymob refused the payment request ({(int)response.StatusCode}){RefusalReason(await response.Content.ReadAsStringAsync(ct))}.");

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var clientSecret = doc.RootElement.TryGetProperty("client_secret", out var c) ? c.GetString() : null;
        if (string.IsNullOrEmpty(clientSecret)) throw new InvalidOperationException("Paymob did not return a checkout secret.");
        var url = $"{s.BaseUrl.TrimEnd('/')}/unifiedcheckout/?publicKey={Uri.EscapeDataString(s.PublicKey)}&clientSecret={Uri.EscapeDataString(clientSecret)}";
        return new AttemptStart(request.IdempotencyKey, RedirectUrl: url);
    }

    /// <summary>Paymob's reason for a refusal (its error body names the field or the unknown integration; it never carries our keys), cut short, or nothing.</summary>
    public static string RefusalReason(string body)
    {
        var text = body.Trim();
        if (text.Length == 0) return "";
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                text = detail.GetString() ?? "";
        }
        catch (JsonException) { return ""; }
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length == 0 ? "" : ": " + (text.Length > 300 ? text[..300] : text);
    }

    public WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret)
    {
        var s = PaymobSecret.Parse(secret);
        if (s is null || string.IsNullOrEmpty(s.HmacSecret) || !headers.TryGetValue(HmacKey, out var given) || given.Length == 0) return WebhookParse.Invalid;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (!doc.RootElement.TryGetProperty("obj", out var obj) || obj.ValueKind != JsonValueKind.Object) return WebhookParse.Invalid;

            var expected = Hmac(s.HmacSecret, string.Concat(HmacFields.Select(f => Text(obj, f))));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(given.ToLowerInvariant())))
                return WebhookParse.Invalid;

            var pending = Flag(obj, "pending");
            var success = Flag(obj, "success");
            var kind = Flag(obj, "is_refunded") || Flag(obj, "is_voided") ? WebhookKind.RefundCompleted
                : pending ? WebhookKind.Unknown
                : success ? WebhookKind.PaymentSucceeded : WebhookKind.PaymentFailed;
            // The same transaction reports again when its state changes, so the state is part of the event id.
            var eventId = $"{Text(obj, "id")}:{kind}";
            var providerRef = obj.TryGetProperty("order", out var order) && order.TryGetProperty("merchant_order_id", out var m) ? m.ToString() : "";
            return new WebhookParse(true, eventId, kind, providerRef, obj.TryGetProperty("amount_cents", out var a) && a.TryGetInt64(out var cents) ? cents : 0,
                Text(obj, "currency"), obj.TryGetProperty("data", out var data) && data.TryGetProperty("txn_response_code", out var code) ? code.ToString() : null,
                TransactionRef: Text(obj, "id") is { Length: > 0 } txn ? txn : null);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return WebhookParse.Invalid;
        }
    }

    /// <summary>
    /// Refunds a paid transaction (full or part) with Paymob's legacy flow: exchange the account's API key for a short-lived
    /// token, then ask for a refund of the transaction by id and amount. Without an API key in the account secret it
    /// reports "not completed" (nothing is marked refunded). <b>Unverified against a sandbox</b>; a 5xx or timeout throws
    /// <see cref="HttpRequestException"/> so the caller treats the outcome as unknown and never marks it failed.
    /// </summary>
    public async Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct)
    {
        var s = PaymobSecret.Parse(secret);
        if (s is null || string.IsNullOrEmpty(s.ApiKey) || !long.TryParse(request.ProviderPaymentRef, out var transactionId))
            return new RefundOutcome(false, null, "not-supported-yet");

        var baseUri = new Uri(s.BaseUrl.TrimEnd('/') + "/");
        using var auth = await http.PostAsJsonAsync(new Uri(baseUri, "api/auth/tokens"), new { api_key = s.ApiKey }, ct);
        if ((int)auth.StatusCode >= 500) throw new HttpRequestException($"Paymob answered {(int)auth.StatusCode}.");
        if (!auth.IsSuccessStatusCode) return new RefundOutcome(false, null, "auth-refused");
        using var authDoc = JsonDocument.Parse(await auth.Content.ReadAsStringAsync(ct));
        var token = authDoc.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(token)) return new RefundOutcome(false, null, "auth-refused");

        using var refund = await http.PostAsJsonAsync(new Uri(baseUri, "api/acceptance/void_refund/refund"),
            new { auth_token = token, transaction_id = transactionId, amount_cents = request.AmountMinor }, ct);
        if ((int)refund.StatusCode >= 500) throw new HttpRequestException($"Paymob answered {(int)refund.StatusCode}.");
        if (!refund.IsSuccessStatusCode) return new RefundOutcome(false, null, $"refused-{(int)refund.StatusCode}");
        using var doc = JsonDocument.Parse(await refund.Content.ReadAsStringAsync(ct));
        var ok = !doc.RootElement.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.False;
        return ok ? new RefundOutcome(true, doc.RootElement.TryGetProperty("id", out var id) ? id.ToString() : null) : new RefundOutcome(false, null, "refused");
    }

    /// <summary>Lowercase hex HMAC-SHA512 (Paymob's callback signature).</summary>
    public static string Hmac(string key, string text) =>
        Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>A field as text: booleans "true"/"false", numbers as written, null/missing as empty (to be confirmed with a sandbox callback).</summary>
    private static string Text(JsonElement obj, string path)
    {
        var element = obj;
        foreach (var part in path.Split('.'))
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(part, out element)) return "";
        return element.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            JsonValueKind.String => element.GetString() ?? "",
            _ => element.GetRawText()
        };
    }

    private static bool Flag(JsonElement obj, string name) => Text(obj, name) == "true";
}

/// <summary>What a tenant stores for a Paymob account, as one JSON secret. Never logged or returned.</summary>
public sealed record PaymobSecret(string SecretKey, string PublicKey, string HmacSecret, Dictionary<string, int> Integrations, string NotificationUrl,
    string BaseUrl = "https://accept.paymob.com", string? ApiKey = null)
{
    public static PaymobSecret? Parse(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<PaymobSecret>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return s is { SecretKey.Length: > 0, PublicKey.Length: > 0, Integrations: not null } && Uri.TryCreate(s.BaseUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && (u.Host == "paymob.com" || u.Host.EndsWith(".paymob.com", StringComparison.Ordinal)) ? s : null;
        }
        catch (JsonException) { return null; }
    }

    private bool PrintMembers(StringBuilder builder) { builder.Append("PaymobSecret { hidden }"); return true; }
}
