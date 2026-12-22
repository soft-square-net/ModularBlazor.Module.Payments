using System.Net;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.PayPal;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Providers;

/// <summary>The PayPal adapter with made-up credentials and stubbed HTTP answers: no network, no real account.</summary>
public class PayPalProviderTests
{
    private static string Secret(string baseUrl = "https://api-m.sandbox.paypal.com") => JsonSerializer.Serialize(new
    {
        clientId = "test_client_id", clientSecret = "test_client_secret", webhookId = "TESTWEBHOOKID", baseUrl
    });

    private const string Token = """{"access_token":"tok_1","token_type":"Bearer"}""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Dictionary<string, string> SignedHeaders() => new()
    {
        ["paypal-transmission-id"] = "tid-1", ["paypal-transmission-time"] = "2026-12-22T20:00:00Z", ["paypal-transmission-sig"] = "sig==",
        ["paypal-cert-url"] = "https://api.sandbox.paypal.com/v1/notifications/certs/CERT-1", ["paypal-auth-algo"] = "SHA256withRSA"
    };

    private const string CaptureCompleted = """
        {"id":"WH-1","event_type":"PAYMENT.CAPTURE.COMPLETED","resource":{"id":"CAP-9","status":"COMPLETED","amount":{"currency_code":"USD","value":"10.50"},
        "supplementary_data":{"related_ids":{"order_id":"ORDER-1"}}}}
        """;

    [Theory]
    [InlineData(0, "0.00")]
    [InlineData(5, "0.05")]
    [InlineData(1050, "10.50")]
    [InlineData(123456, "1234.56")]
    public void Amounts_are_written_with_two_decimals_from_integers(long minor, string text)
    {
        Assert.Equal(text, PayPalPaymentProvider.FormatAmount(minor));
        Assert.True(PayPalPaymentProvider.TryMinor(text, out var back));
        Assert.Equal(minor, back);
    }

    [Theory]
    [InlineData("10.505")]
    [InlineData("-1.00")]
    [InlineData("abc")]
    [InlineData(null)]
    public void Odd_amounts_are_not_accepted(string? text) => Assert.False(PayPalPaymentProvider.TryMinor(text, out _));

    [Fact]
    public async Task Create_attempt_gets_a_token_posts_the_order_with_an_idempotency_key_and_returns_the_approval_link()
    {
        var handler = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.Created, """{"id":"ORDER-1","status":"PAYER_ACTION_REQUIRED","links":[{"rel":"self","href":"https://x/self"},{"rel":"payer-action","href":"https://www.sandbox.paypal.com/checkoutnow?token=ORDER-1"}]}""")]);
        var start = await new PayPalPaymentProvider(new HttpClient(handler)).CreateAttemptAsync(
            new AttemptRequest("pi_1", PaymentMethods.PayPal, 1050, "USD", "pi_1:attempt:1", "https://shop.example/payments/pay/pi_1/result"), Secret(), Ct);

        Assert.Equal("ORDER-1", start.ProviderRef);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=ORDER-1", start.RedirectUrl);
        Assert.Equal("https://api-m.sandbox.paypal.com/v1/oauth2/token", handler.Urls[0]);
        Assert.StartsWith("Basic ", handler.Requests[0].Headers.Authorization!.ToString());
        Assert.Equal("https://api-m.sandbox.paypal.com/v2/checkout/orders", handler.Urls[1]);
        Assert.Equal("Bearer tok_1", handler.Requests[1].Headers.Authorization!.ToString());
        Assert.Equal("pi_1:attempt:1", handler.Requests[1].Headers.GetValues("PayPal-Request-Id").Single());
        using var sent = JsonDocument.Parse(handler.Bodies[1]);
        var unit = sent.RootElement.GetProperty("purchase_units")[0];
        Assert.Equal("10.50", unit.GetProperty("amount").GetProperty("value").GetString());
        Assert.Equal("USD", unit.GetProperty("amount").GetProperty("currency_code").GetString());
        Assert.Equal("pi_1", unit.GetProperty("custom_id").GetString());
        Assert.Equal("CAPTURE", sent.RootElement.GetProperty("intent").GetString());
    }

    [Fact]
    public async Task Create_attempt_errors_are_split_into_retryable_and_final()
    {
        var req = new AttemptRequest("pi_1", PaymentMethods.PayPal, 100, "USD", "k", "https://shop.example/r");
        await Assert.ThrowsAsync<HttpRequestException>(() => new PayPalPaymentProvider(new HttpClient(new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.BadGateway, "")]))).CreateAttemptAsync(req, Secret(), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PayPalPaymentProvider(new HttpClient(new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.UnprocessableEntity, "{}")]))).CreateAttemptAsync(req, Secret(), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PayPalPaymentProvider(new HttpClient(new Sequence([(HttpStatusCode.Unauthorized, "{}")]))).CreateAttemptAsync(req, Secret(), Ct));
    }

    [Fact]
    public async Task A_webhook_PayPal_verifies_becomes_a_paid_report_with_the_order_and_capture_ids()
    {
        var handler = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.OK, """{"verification_status":"SUCCESS"}""")]);
        var r = await new PayPalPaymentProvider(new HttpClient(handler)).VerifyWebhookAsync(CaptureCompleted, SignedHeaders(), Secret(), Ct);

        Assert.True(r.Valid);
        Assert.Equal(WebhookKind.PaymentSucceeded, r.Kind);
        Assert.Equal("ORDER-1", r.ProviderRef);
        Assert.Equal("CAP-9", r.TransactionRef);
        Assert.Equal(1050, r.AmountMinor);
        Assert.Equal("USD", r.Currency);
        Assert.Equal("WH-1", r.EventId);
        // The verify call carries the headers and the event exactly as received, and our webhook id.
        Assert.Equal("https://api-m.sandbox.paypal.com/v1/notifications/verify-webhook-signature", handler.Urls[1]);
        using var sent = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal("TESTWEBHOOKID", sent.RootElement.GetProperty("webhook_id").GetString());
        Assert.Equal("tid-1", sent.RootElement.GetProperty("transmission_id").GetString());
        Assert.Equal("CAP-9", sent.RootElement.GetProperty("webhook_event").GetProperty("resource").GetProperty("id").GetString());
    }

    [Fact]
    public async Task A_failed_verification_missing_headers_or_a_bad_body_are_rejected_and_a_server_error_is_not_a_bad_signature()
    {
        PayPalPaymentProvider P(params (HttpStatusCode, string)[] answers) => new(new HttpClient(new Sequence(answers)));
        Assert.False((await P((HttpStatusCode.OK, Token), (HttpStatusCode.OK, """{"verification_status":"FAILURE"}""")).VerifyWebhookAsync(CaptureCompleted, SignedHeaders(), Secret(), Ct)).Valid);
        Assert.False((await P().VerifyWebhookAsync(CaptureCompleted, new Dictionary<string, string>(), Secret(), Ct)).Valid);
        Assert.False((await P().VerifyWebhookAsync("not json", SignedHeaders(), Secret(), Ct)).Valid);
        Assert.False((await P().VerifyWebhookAsync(CaptureCompleted, SignedHeaders(), "not json", Ct)).Valid);
        await Assert.ThrowsAsync<HttpRequestException>(async () => await P((HttpStatusCode.OK, Token), (HttpStatusCode.BadGateway, "")).VerifyWebhookAsync(CaptureCompleted, SignedHeaders(), Secret(), Ct));
        Assert.False(new PayPalPaymentProvider(new HttpClient()).VerifyWebhook(CaptureCompleted, SignedHeaders(), Secret()).Valid); // the pure check never trusts a body
    }

    [Fact]
    public async Task Denied_and_refunded_captures_map_to_their_kinds()
    {
        async Task<WebhookKind> K(string eventType)
        {
            var body = CaptureCompleted.Replace("PAYMENT.CAPTURE.COMPLETED", eventType);
            return (await new PayPalPaymentProvider(new HttpClient(new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.OK, """{"verification_status":"SUCCESS"}""")])))
                .VerifyWebhookAsync(body, SignedHeaders(), Secret(), Ct)).Kind;
        }
        Assert.Equal(WebhookKind.PaymentFailed, await K("PAYMENT.CAPTURE.DENIED"));
        Assert.Equal(WebhookKind.RefundCompleted, await K("PAYMENT.CAPTURE.REFUNDED"));
        Assert.Equal(WebhookKind.Unknown, await K("CHECKOUT.ORDER.APPROVED"));
    }

    private const string CapturedOrder = """
        {"id":"ORDER-1","status":"COMPLETED","purchase_units":[{"payments":{"captures":[{"id":"CAP-9","status":"COMPLETED","amount":{"currency_code":"USD","value":"10.50"}}]}}]}
        """;

    [Fact]
    public async Task Confirm_captures_the_order_and_reports_the_capture()
    {
        var handler = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.Created, CapturedOrder)]);
        var r = await new PayPalPaymentProvider(new HttpClient(handler)).ConfirmAsync(new ConfirmRequest("ORDER-1", "pi_1:attempt:1"), Secret(), Ct);

        Assert.NotNull(r);
        Assert.Equal(WebhookKind.PaymentSucceeded, r.Kind);
        Assert.Equal("CAP-9", r.TransactionRef);
        Assert.Equal(1050, r.AmountMinor);
        Assert.Equal("https://api-m.sandbox.paypal.com/v2/checkout/orders/ORDER-1/capture", handler.Urls[1]);
        Assert.Equal("pi_1:attempt:1:capture", handler.Requests[1].Headers.GetValues("PayPal-Request-Id").Single());
    }

    [Fact]
    public async Task Confirm_waits_when_the_payer_has_not_approved_and_reads_the_order_when_it_was_already_captured()
    {
        var notApproved = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.UnprocessableEntity, """{"name":"UNPROCESSABLE_ENTITY","details":[{"issue":"ORDER_NOT_APPROVED"}]}""")]);
        var waiting = await new PayPalPaymentProvider(new HttpClient(notApproved)).ConfirmAsync(new ConfirmRequest("ORDER-1", "k"), Secret(), Ct);
        Assert.Equal(WebhookKind.Unknown, waiting!.Kind);
        Assert.Equal("ORDER_NOT_APPROVED", waiting.Code);

        var already = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.UnprocessableEntity, """{"details":[{"issue":"ORDER_ALREADY_CAPTURED"}]}"""), (HttpStatusCode.OK, CapturedOrder)]);
        var done = await new PayPalPaymentProvider(new HttpClient(already)).ConfirmAsync(new ConfirmRequest("ORDER-1", "k"), Secret(), Ct);
        Assert.Equal(WebhookKind.PaymentSucceeded, done!.Kind);
        Assert.Equal("https://api-m.sandbox.paypal.com/v2/checkout/orders/ORDER-1", already.Urls[2]);

        await Assert.ThrowsAsync<HttpRequestException>(() => new PayPalPaymentProvider(new HttpClient(new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.BadGateway, "")])))
            .ConfirmAsync(new ConfirmRequest("ORDER-1", "k"), Secret(), Ct));
    }

    [Fact]
    public async Task Refund_posts_to_the_capture_with_the_amount_and_the_key()
    {
        var handler = new Sequence([(HttpStatusCode.OK, Token), (HttpStatusCode.Created, """{"id":"RF-1","status":"COMPLETED"}""")]);
        var r = await new PayPalPaymentProvider(new HttpClient(handler)).RefundAsync(new RefundRequest("CAP-9", 400, "USD", "pi_1:refund:3", "damaged"), Secret(), Ct);

        Assert.True(r.Completed);
        Assert.Equal("RF-1", r.ProviderRef);
        Assert.Equal("https://api-m.sandbox.paypal.com/v2/payments/captures/CAP-9/refund", handler.Urls[1]);
        Assert.Equal("pi_1:refund:3", handler.Requests[1].Headers.GetValues("PayPal-Request-Id").Single());
        using var sent = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal("4.00", sent.RootElement.GetProperty("amount").GetProperty("value").GetString());
    }

    [Fact]
    public async Task Refund_pending_is_accepted_a_refusal_is_not_and_a_server_error_is_unknown()
    {
        RefundRequest req = new("CAP-9", 400, "USD", "k", "r");
        PayPalPaymentProvider P(params (HttpStatusCode, string)[] a) => new(new HttpClient(new Sequence(a)));
        Assert.True((await P((HttpStatusCode.OK, Token), (HttpStatusCode.Created, """{"id":"RF-2","status":"PENDING"}""")).RefundAsync(req, Secret(), Ct)).Completed);
        var refused = await P((HttpStatusCode.OK, Token), (HttpStatusCode.UnprocessableEntity, """{"details":[{"issue":"CAPTURE_FULLY_REFUNDED"}]}""")).RefundAsync(req, Secret(), Ct);
        Assert.False(refused.Completed);
        Assert.Equal("CAPTURE_FULLY_REFUNDED", refused.Code);
        await Assert.ThrowsAsync<HttpRequestException>(() => P((HttpStatusCode.OK, Token), (HttpStatusCode.GatewayTimeout, "")).RefundAsync(req, Secret(), Ct));
        Assert.False((await P().RefundAsync(req with { ProviderPaymentRef = "" }, Secret(), Ct)).Completed);
    }

    [Fact]
    public void Only_the_two_PayPal_hosts_over_https_are_accepted_and_the_secret_is_never_printed()
    {
        Assert.NotNull(PayPalSecret.Parse(Secret()));
        Assert.NotNull(PayPalSecret.Parse(Secret("https://api-m.paypal.com")));
        Assert.Null(PayPalSecret.Parse(Secret("https://evil.example")));
        Assert.Null(PayPalSecret.Parse(Secret("http://api-m.paypal.com")));
        var text = PayPalSecret.Parse(Secret())!.ToString();
        Assert.DoesNotContain("test_client_secret", text);
        Assert.DoesNotContain("TESTWEBHOOKID", text);
    }

    [Fact]
    public void PayPal_takes_dollars_and_euros_not_piasters()
    {
        var p = new PayPalPaymentProvider(new HttpClient());
        Assert.Contains("USD", p.Currencies!);
        Assert.DoesNotContain("EGP", p.Currencies!);
    }

    private sealed class Sequence((HttpStatusCode Status, string Json)[] answers) : HttpMessageHandler
    {
        private int _next;
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Urls { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Urls.Add(request.RequestUri!.ToString());
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            var (status, json) = answers[Math.Min(_next++, answers.Length - 1)];
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
