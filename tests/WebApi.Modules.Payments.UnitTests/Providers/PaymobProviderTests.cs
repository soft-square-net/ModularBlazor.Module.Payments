using System.Net;
using System.Text;
using System.Text.Json;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Paymob;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Providers;

/// <summary>The Paymob adapter with made-up keys and a stubbed HTTP handler: no network, no real account.</summary>
public class PaymobProviderTests
{
    private const string Hmac = "test-hmac-secret";

    private static string Secret(string baseUrl = "https://accept.paymob.com") => JsonSerializer.Serialize(new
    {
        secretKey = "test_secret_key", publicKey = "test_public_key", hmacSecret = Hmac,
        integrations = new Dictionary<string, int> { ["card"] = 111, ["meeza"] = 222 },
        notificationUrl = "https://shop.example/payments/webhooks/paymob", baseUrl
    });

    private static string Callback(bool success = true, bool pending = false, bool refunded = false, string merchantOrderId = "pi_1:attempt:1", string? pan = "2346") =>
        JsonSerializer.Serialize(new
        {
            type = "TRANSACTION",
            obj = new
            {
                amount_cents = 15000, created_at = "2026-12-22T18:39:44.719228", currency = "EGP", error_occured = false, has_parent_transaction = false,
                id = 2556706, integration_id = 111, is_3d_secure = true, is_auth = false, is_capture = false, is_refunded = refunded,
                is_standalone_payment = true, is_voided = false, order = new { id = 4778239, merchant_order_id = merchantOrderId }, owner = 4705,
                pending, source_data = new { pan, sub_type = "MasterCard", type = "card" }, success, data = new { txn_response_code = "APPROVED" }
            }
        });

    private static string Sign(string body)
    {
        var o = JsonDocument.Parse(body).RootElement.GetProperty("obj");
        string T(string path)
        {
            var e = o;
            foreach (var p in path.Split('.')) { if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return ""; }
            return e.ValueKind switch { JsonValueKind.True => "true", JsonValueKind.False => "false", JsonValueKind.Null => "", JsonValueKind.String => e.GetString()!, _ => e.GetRawText() };
        }
        return PaymobPaymentProvider.Hmac(Hmac, string.Concat(PaymobPaymentProvider.HmacFields.Select(T)));
    }

    private static Dictionary<string, string> H(string hmac) => new() { ["hmac"] = hmac };

    [Fact]
    public void Hmac_matches_the_documented_worked_example_text()
    {
        // The documented example text (from public Paymob guides); only the digest depends on a secret.
        const string text = "1002020-03-25T18:39:44.719228EGPfalsefalse25567066741truefalsefalsefalsetruefalse47782394705false2346MasterCardcardtrue";
        var digest = PaymobPaymentProvider.Hmac("k", text);
        Assert.Equal(128, digest.Length);
        Assert.Equal(digest, digest.ToLowerInvariant());
    }

    [Fact]
    public void A_signed_success_callback_is_a_paid_report_with_our_attempt_reference()
    {
        var body = Callback();
        var r = new PaymobPaymentProvider(new HttpClient()).VerifyWebhook(body, H(Sign(body)), Secret());
        Assert.True(r.Valid);
        Assert.Equal(WebhookKind.PaymentSucceeded, r.Kind);
        Assert.Equal("pi_1:attempt:1", r.ProviderRef);
        Assert.Equal(15000, r.AmountMinor);
        Assert.Equal("EGP", r.Currency);
        Assert.Equal("2556706:PaymentSucceeded", r.EventId);
        Assert.Equal("2556706", r.TransactionRef);
    }

    [Fact]
    public void Failed_pending_and_refunded_callbacks_map_to_their_kinds()
    {
        var p = new PaymobPaymentProvider(new HttpClient());
        WebhookKind K(string b) => p.VerifyWebhook(b, H(Sign(b)), Secret()).Kind;
        Assert.Equal(WebhookKind.PaymentFailed, K(Callback(success: false)));
        Assert.Equal(WebhookKind.Unknown, K(Callback(success: false, pending: true)));
        Assert.Equal(WebhookKind.RefundCompleted, K(Callback(refunded: true)));
    }

    [Fact]
    public void A_null_card_number_still_verifies_when_it_is_signed_as_empty()
    {
        var body = Callback(pan: null);
        Assert.True(new PaymobPaymentProvider(new HttpClient()).VerifyWebhook(body, H(Sign(body)), Secret()).Valid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("deadbeef")]
    public void A_wrong_or_empty_signature_is_rejected(string given)
    {
        Assert.False(new PaymobPaymentProvider(new HttpClient()).VerifyWebhook(Callback(), H(given), Secret()).Valid);
    }

    [Fact]
    public void A_changed_amount_breaks_the_signature_and_missing_header_or_bad_secret_is_rejected()
    {
        var p = new PaymobPaymentProvider(new HttpClient());
        var body = Callback();
        var sig = Sign(body);
        Assert.False(p.VerifyWebhook(body.Replace("15000", "100"), H(sig), Secret()).Valid);
        Assert.False(p.VerifyWebhook(body, new Dictionary<string, string>(), Secret()).Valid);
        Assert.False(p.VerifyWebhook(body, H(sig), "not json").Valid);
        Assert.False(p.VerifyWebhook("not json", H(sig), Secret()).Valid);
    }

    [Fact]
    public void A_secret_with_a_foreign_host_is_not_accepted()
    {
        Assert.Null(PaymobSecret.Parse(Secret("https://evil.example")));
        Assert.Null(PaymobSecret.Parse(Secret("http://accept.paymob.com")));
        Assert.NotNull(PaymobSecret.Parse(Secret("https://ksa.paymob.com")));
    }

    [Fact]
    public async Task Create_attempt_posts_an_intention_and_returns_the_checkout_url()
    {
        var handler = new StubHandler(HttpStatusCode.Created, """{"id":"i1","client_secret":"cs_test_1","status":"intended"}""");
        var start = await new PaymobPaymentProvider(new HttpClient(handler)).CreateAttemptAsync(
            new AttemptRequest("pi_1", PaymentMethods.Meeza, 15000, "EGP", "pi_1:attempt:1", "/pay/pi_1/result"), Secret(), TestContext.Current.CancellationToken);

        Assert.Equal("pi_1:attempt:1", start.ProviderRef);
        Assert.Equal("https://accept.paymob.com/unifiedcheckout/?publicKey=test_public_key&clientSecret=cs_test_1", start.RedirectUrl);
        Assert.Equal("https://accept.paymob.com/v1/intention/", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Token test_secret_key", handler.Request.Headers.Authorization!.ToString());
        using var sent = JsonDocument.Parse(handler.Body!);
        Assert.Equal(15000, sent.RootElement.GetProperty("amount").GetInt64());
        Assert.Equal(222, sent.RootElement.GetProperty("payment_methods")[0].GetInt32());
        Assert.Equal("pi_1:attempt:1", sent.RootElement.GetProperty("special_reference").GetString());
        // The sandbox refuses an email that is not an email ("NA" gave a 400), so the placeholder looks like one.
        Assert.Contains("@", sent.RootElement.GetProperty("billing_data").GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("""{"detail":"Integration ID does not exist in our system ."}""", ": Integration ID does not exist in our system .")]
    [InlineData("""{"billing_data":{"email":["Enter a valid email address."]}}""", """: {"billing_data":{"email":["Enter a valid email address."]}}""")]
    [InlineData("", "")]
    [InlineData("<html>Bad request</html>", "")]
    public void A_refusal_carries_paymobs_reason_when_it_has_one(string body, string expected) =>
        Assert.Equal(expected, PaymobPaymentProvider.RefusalReason(body));

    [Fact]
    public async Task A_refused_attempt_says_why_and_never_includes_the_keys()
    {
        var req = new AttemptRequest("pi_1", PaymentMethods.Card, 100, "EGP", "k", "/r");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new PaymobPaymentProvider(new HttpClient(new StubHandler(HttpStatusCode.NotFound, """{"detail":"Integration ID does not exist in our system ."}""")))
            .CreateAttemptAsync(req, Secret(), TestContext.Current.CancellationToken));
        Assert.Contains("(404): Integration ID does not exist", ex.Message);
        Assert.DoesNotContain("test_secret_key", ex.Message);
    }

    [Fact]
    public async Task Create_attempt_errors_are_split_into_retryable_and_final()
    {
        var req = new AttemptRequest("pi_1", PaymentMethods.Card, 100, "EGP", "k", "/r");
        await Assert.ThrowsAsync<HttpRequestException>(() => new PaymobPaymentProvider(new HttpClient(new StubHandler(HttpStatusCode.BadGateway, ""))).CreateAttemptAsync(req, Secret(), TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PaymobPaymentProvider(new HttpClient(new StubHandler(HttpStatusCode.BadRequest, "{}"))).CreateAttemptAsync(req, Secret(), TestContext.Current.CancellationToken));
        // A method the account has no integration for fails before any call.
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PaymobPaymentProvider(new HttpClient(new StubHandler(HttpStatusCode.OK, "{}")))
            .CreateAttemptAsync(req with { Method = PaymentMethods.PayPal }, Secret(), TestContext.Current.CancellationToken));
    }

    private static string SecretWithApiKey() => Secret().Replace("\"notificationUrl\"", "\"apiKey\":\"test_api_key\",\"notificationUrl\"");

    [Fact]
    public async Task Refund_gets_a_token_then_asks_for_the_refund_of_the_transaction()
    {
        var handler = new SequenceHandler([(HttpStatusCode.Created, """{"token":"tok_1"}"""), (HttpStatusCode.OK, """{"id":9001,"success":true}""")]);
        var outcome = await new PaymobPaymentProvider(new HttpClient(handler)).RefundAsync(
            new RefundRequest("2556706", 4000, "EGP", "pi_1:refund:1", "damaged"), SecretWithApiKey(), TestContext.Current.CancellationToken);

        Assert.True(outcome.Completed);
        Assert.Equal("9001", outcome.ProviderRef);
        Assert.Equal("https://accept.paymob.com/api/auth/tokens", handler.Urls[0]);
        Assert.Equal("https://accept.paymob.com/api/acceptance/void_refund/refund", handler.Urls[1]);
        using var sent = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal("tok_1", sent.RootElement.GetProperty("auth_token").GetString());
        Assert.Equal(2556706, sent.RootElement.GetProperty("transaction_id").GetInt64());
        Assert.Equal(4000, sent.RootElement.GetProperty("amount_cents").GetInt64());
    }

    [Fact]
    public async Task Refund_without_an_api_key_or_with_a_refusal_is_not_completed_and_a_server_error_is_unknown()
    {
        var req = new RefundRequest("2556706", 4000, "EGP", "k", "r");
        var ct = TestContext.Current.CancellationToken;
        Assert.False((await new PaymobPaymentProvider(new HttpClient(new StubHandler(HttpStatusCode.OK, "{}"))).RefundAsync(req, Secret(), ct)).Completed);
        Assert.False((await new PaymobPaymentProvider(new HttpClient(new SequenceHandler([(HttpStatusCode.OK, """{"token":"t"}"""), (HttpStatusCode.BadRequest, "{}")])))
            .RefundAsync(req, SecretWithApiKey(), ct)).Completed);
        await Assert.ThrowsAsync<HttpRequestException>(() => new PaymobPaymentProvider(new HttpClient(new SequenceHandler([(HttpStatusCode.OK, """{"token":"t"}"""), (HttpStatusCode.BadGateway, "")])))
            .RefundAsync(req, SecretWithApiKey(), ct));
    }

    [Fact]
    public void The_secret_is_never_printed()
    {
        Assert.DoesNotContain("test_secret_key", PaymobSecret.Parse(Secret())!.ToString());
        Assert.DoesNotContain(Hmac, PaymobSecret.Parse(Secret())!.ToString());
    }

    private sealed class SequenceHandler((HttpStatusCode Status, string Json)[] answers) : HttpMessageHandler
    {
        private int _next;
        public List<string> Urls { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Urls.Add(request.RequestUri!.ToString());
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
            var (status, json) = answers[Math.Min(_next++, answers.Length - 1)];
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class StubHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
