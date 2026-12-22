using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Providers.PayPal;

/// <summary>
/// PayPal Orders v2: we create an order on the server, send the payer to PayPal's own page to approve it, then capture it
/// from the server when the payer comes back (<see cref="ConfirmAsync"/>) or when PayPal's webhook says so. The payer's
/// PayPal login and funding source never touch this module. Webhooks are checked with PayPal's own
/// <i>verify-webhook-signature</i> API (so the check needs a call: <see cref="VerifyWebhookAsync"/>).
/// <para>
/// Status: written from public PayPal documentation, <b>not yet run against the PayPal sandbox</b>. The account secret is a
/// JSON document (<see cref="PayPalSecret"/>). PayPal does not take EGP, so this adapter offers USD and EUR only.
/// </para>
/// </summary>
public sealed class PayPalPaymentProvider(HttpClient http) : IPaymentProvider
{
    public const string ProviderKey = "paypal";

    public string Key => ProviderKey;

    public IReadOnlyList<string> Methods { get; } = [PaymentMethods.PayPal];

    public IReadOnlyList<string>? Currencies { get; } = ["USD", "EUR"];

    public async Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct)
    {
        var s = PayPalSecret.Parse(secret) ?? throw new InvalidOperationException("The PayPal account secret is not valid.");
        var token = await TokenAsync(s, ct);
        var body = new
        {
            intent = "CAPTURE",
            purchase_units = new[]
            {
                new { reference_id = "default", custom_id = request.IntentId, amount = new { currency_code = request.Currency, value = FormatAmount(request.AmountMinor) } }
            },
            payment_source = new
            {
                paypal = new { experience_context = new { return_url = request.ReturnUrl, cancel_url = request.ReturnUrl, user_action = "PAY_NOW", shipping_preference = "NO_SHIPPING" } }
            }
        };
        using var message = Authorized(HttpMethod.Post, s, "v2/checkout/orders", token, request.IdempotencyKey);
        message.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(message, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)response.StatusCode}.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"PayPal refused the order ({(int)response.StatusCode}).");

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var orderId = doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
        var approve = doc.RootElement.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array
            ? links.EnumerateArray().FirstOrDefault(l => l.TryGetProperty("rel", out var rel) && rel.GetString() is "payer-action" or "approve")
            : default;
        var url = approve.ValueKind == JsonValueKind.Object && approve.TryGetProperty("href", out var href) ? href.GetString() : null;
        if (string.IsNullOrEmpty(orderId) || string.IsNullOrEmpty(url)) throw new InvalidOperationException("PayPal did not return an order to approve.");
        return new AttemptStart(orderId, RedirectUrl: url);
    }

    /// <summary>PayPal's check needs a network call; use <see cref="VerifyWebhookAsync"/>.</summary>
    public WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret) => WebhookParse.Invalid;

    public async ValueTask<WebhookParse> VerifyWebhookAsync(string rawBody, IReadOnlyDictionary<string, string> headers, string secret, CancellationToken ct)
    {
        var s = PayPalSecret.Parse(secret);
        if (s is null || string.IsNullOrEmpty(s.WebhookId) || !TryHeader(headers, "paypal-transmission-id", out var tid) || !TryHeader(headers, "paypal-transmission-time", out var time) ||
            !TryHeader(headers, "paypal-transmission-sig", out var sig) || !TryHeader(headers, "paypal-cert-url", out var cert) || !TryHeader(headers, "paypal-auth-algo", out var algo))
            return WebhookParse.Invalid;
        try { using var _ = JsonDocument.Parse(rawBody); } catch (JsonException) { return WebhookParse.Invalid; }

        // PayPal checks the signature over the event exactly as sent, so the raw body is embedded unchanged.
        var buffer = new MemoryStream();
        await using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("auth_algo", algo); w.WriteString("cert_url", cert); w.WriteString("transmission_id", tid);
            w.WriteString("transmission_sig", sig); w.WriteString("transmission_time", time); w.WriteString("webhook_id", s.WebhookId);
            w.WritePropertyName("webhook_event"); w.WriteRawValue(rawBody);
            w.WriteEndObject();
        }
        var token = await TokenAsync(s, ct);
        using var message = Authorized(HttpMethod.Post, s, "v1/notifications/verify-webhook-signature", token, null);
        message.Content = new ByteArrayContent(buffer.ToArray());
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await http.SendAsync(message, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)response.StatusCode}."); // not a bad signature: PayPal retries the webhook
        if (!response.IsSuccessStatusCode) return WebhookParse.Invalid;
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!(result.RootElement.TryGetProperty("verification_status", out var status) && status.GetString() == "SUCCESS")) return WebhookParse.Invalid;

        using var ev = JsonDocument.Parse(rawBody);
        var root = ev.RootElement;
        var kind = (root.TryGetProperty("event_type", out var et) ? et.GetString() : null) switch
        {
            "PAYMENT.CAPTURE.COMPLETED" => WebhookKind.PaymentSucceeded,
            "PAYMENT.CAPTURE.DENIED" or "PAYMENT.CAPTURE.DECLINED" => WebhookKind.PaymentFailed,
            "PAYMENT.CAPTURE.REFUNDED" => WebhookKind.RefundCompleted,
            _ => WebhookKind.Unknown
        };
        if (!root.TryGetProperty("resource", out var res) || res.ValueKind != JsonValueKind.Object) return new WebhookParse(true, Str(root, "id"), kind);
        var orderId = res.TryGetProperty("supplementary_data", out var sd) && sd.TryGetProperty("related_ids", out var rel) && rel.TryGetProperty("order_id", out var oid) ? oid.GetString() ?? "" : "";
        var (minor, currency) = AmountOf(res);
        return new WebhookParse(true, Str(root, "id"), kind, orderId, minor, currency, Str(res, "status"), Str(res, "id") is { Length: > 0 } cap ? cap : null);
    }

    /// <summary>Captures the approved order (or reads it when already captured). Pending (not approved yet) reports <see cref="WebhookKind.Unknown"/>.</summary>
    public async Task<WebhookParse?> ConfirmAsync(ConfirmRequest request, string secret, CancellationToken ct)
    {
        var s = PayPalSecret.Parse(secret) ?? throw new InvalidOperationException("The PayPal account secret is not valid.");
        var token = await TokenAsync(s, ct);
        using var capture = Authorized(HttpMethod.Post, s, $"v2/checkout/orders/{Uri.EscapeDataString(request.ProviderRef)}/capture", token, request.IdempotencyKey + ":capture");
        capture.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(capture, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)response.StatusCode}.");
        if (response.IsSuccessStatusCode) return OrderOutcome(text, request.ProviderRef);

        var issue = IssueOf(text);
        if (issue == "ORDER_ALREADY_CAPTURED")
        {
            using var get = Authorized(HttpMethod.Get, s, $"v2/checkout/orders/{Uri.EscapeDataString(request.ProviderRef)}", token, null);
            using var order = await http.SendAsync(get, ct);
            if ((int)order.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)order.StatusCode}.");
            if (order.IsSuccessStatusCode) return OrderOutcome(await order.Content.ReadAsStringAsync(ct), request.ProviderRef);
        }
        // Not approved yet (or any other refusal): still waiting; the payer may come back, or the webhook decides.
        return new WebhookParse(true, "", WebhookKind.Unknown, request.ProviderRef, Code: issue);
    }

    public async Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct)
    {
        var s = PayPalSecret.Parse(secret);
        if (s is null || string.IsNullOrEmpty(request.ProviderPaymentRef)) return new RefundOutcome(false, null, "not-supported");
        var token = await TokenAsync(s, ct);
        using var message = Authorized(HttpMethod.Post, s, $"v2/payments/captures/{Uri.EscapeDataString(request.ProviderPaymentRef)}/refund", token, request.IdempotencyKey);
        var note = request.Reason.Length > 255 ? request.Reason[..255] : request.Reason;
        message.Content = JsonContent.Create(new { amount = new { value = FormatAmount(request.AmountMinor), currency_code = request.Currency }, note_to_payer = note });
        using var response = await http.SendAsync(message, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)response.StatusCode}.");
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) return new RefundOutcome(false, null, IssueOf(text) ?? $"refused-{(int)response.StatusCode}");
        using var doc = JsonDocument.Parse(text);
        var status = Str(doc.RootElement, "status");
        // PENDING is accepted by PayPal and settles later: it is not a failure (a failure would free the amount for a second refund).
        return status is "COMPLETED" or "PENDING" ? new RefundOutcome(true, Str(doc.RootElement, "id")) : new RefundOutcome(false, null, status);
    }

    // ---- helpers ----

    private async Task<string> TokenAsync(PayPalSecret s, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(s.BaseUrl.TrimEnd('/') + "/"), "v1/oauth2/token"));
        message.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{s.ClientId}:{s.ClientSecret}")));
        message.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" });
        using var response = await http.SendAsync(message, ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException($"PayPal answered {(int)response.StatusCode}.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("PayPal refused the account's client id and secret.");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? token : throw new InvalidOperationException("PayPal did not return an access token.");
    }

    private static HttpRequestMessage Authorized(HttpMethod method, PayPalSecret s, string path, string token, string? requestId)
    {
        var message = new HttpRequestMessage(method, new Uri(new Uri(s.BaseUrl.TrimEnd('/') + "/"), path));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (requestId is not null) message.Headers.TryAddWithoutValidation("PayPal-Request-Id", requestId); // PayPal's idempotency header
        return message;
    }

    private static WebhookParse OrderOutcome(string json, string orderId)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!(root.TryGetProperty("purchase_units", out var units) && units.ValueKind == JsonValueKind.Array && units.GetArrayLength() > 0 &&
              units[0].TryGetProperty("payments", out var payments) && payments.TryGetProperty("captures", out var caps) && caps.ValueKind == JsonValueKind.Array && caps.GetArrayLength() > 0))
            return new WebhookParse(true, "", WebhookKind.Unknown, orderId, Code: Str(root, "status"));
        var cap = caps[0];
        var status = Str(cap, "status");
        var kind = status switch { "COMPLETED" => WebhookKind.PaymentSucceeded, "DECLINED" or "FAILED" => WebhookKind.PaymentFailed, _ => WebhookKind.Unknown };
        var (minor, currency) = AmountOf(cap);
        return new WebhookParse(true, "", kind, orderId, minor, currency, status, Str(cap, "id") is { Length: > 0 } id ? id : null);
    }

    private static string? IssueOf(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Array && d.GetArrayLength() > 0 && d[0].TryGetProperty("issue", out var issue))
                return issue.GetString();
            return doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static (long Minor, string Currency) AmountOf(JsonElement element) =>
        element.TryGetProperty("amount", out var a) && a.TryGetProperty("value", out var v) && TryMinor(v.GetString(), out var minor)
            ? (minor, Str(a, "currency_code")) : (-1, "");

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool TryHeader(IReadOnlyDictionary<string, string> headers, string name, out string value) =>
        headers.TryGetValue(name, out value!) && !string.IsNullOrEmpty(value);

    /// <summary>"10.50" for 1050 minor units (two decimals), with integer maths only.</summary>
    public static string FormatAmount(long minor) =>
        $"{minor / 100}.{minor % 100:D2}";

    /// <summary>"10.50" to 1050; false for anything that is not a plain amount with at most two decimals.</summary>
    public static bool TryMinor(string? text, out long minor)
    {
        minor = 0;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) || d < 0) return false;
        var scaled = d * 100m;
        if (scaled != decimal.Truncate(scaled)) return false;
        minor = (long)scaled;
        return true;
    }
}

/// <summary>What a tenant stores for a PayPal account, as one JSON secret. Never logged or returned.</summary>
public sealed record PayPalSecret(string ClientId, string ClientSecret, string WebhookId, string BaseUrl = "https://api-m.paypal.com")
{
    public static PayPalSecret? Parse(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<PayPalSecret>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return s is { ClientId.Length: > 0, ClientSecret.Length: > 0 } && Uri.TryCreate(s.BaseUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
                   u.Host is "api-m.paypal.com" or "api-m.sandbox.paypal.com" ? s : null;
        }
        catch (JsonException) { return null; }
    }

    private bool PrintMembers(StringBuilder builder) { builder.Append("PayPalSecret { hidden }"); return true; }
}
