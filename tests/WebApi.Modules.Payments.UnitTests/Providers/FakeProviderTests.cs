using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Providers;

/// <summary>The fake provider's webhook check, with a test-only secret written in this file. No network.</summary>
public class FakeProviderTests
{
    private const string TestSecret = "test-only-secret-not-a-credential";
    private readonly FakePaymentProvider _provider = new();

    private static Dictionary<string, string> Headers(string body, string secret = TestSecret) =>
        new() { [FakePaymentProvider.SignatureHeader] = FakePaymentProvider.Sign(secret, body) };

    [Fact]
    public void AcceptsABodySignedWithTheSecret()
    {
        var body = FakePaymentProvider.Body("evt-1", "payment.succeeded", "fake_abc", 10_000, "EGP", "approved");

        var parsed = _provider.VerifyWebhook(body, Headers(body), TestSecret);

        parsed.Valid.ShouldBeTrue();
        parsed.Kind.ShouldBe(WebhookKind.PaymentSucceeded);
        parsed.EventId.ShouldBe("evt-1");
        parsed.AmountMinor.ShouldBe(10_000);
        parsed.Currency.ShouldBe("EGP");
    }

    [Fact]
    public void RejectsATamperedBodyAWrongSecretAndAMissingSignature()
    {
        var body = FakePaymentProvider.Body("evt-1", "payment.succeeded", "fake_abc", 10_000, "EGP");
        var tampered = body.Replace("10000", "1");

        _provider.VerifyWebhook(tampered, Headers(body), TestSecret).Valid.ShouldBeFalse();
        _provider.VerifyWebhook(body, Headers(body, "another-secret"), TestSecret).Valid.ShouldBeFalse();
        _provider.VerifyWebhook(body, new Dictionary<string, string>(), TestSecret).Valid.ShouldBeFalse();
        _provider.VerifyWebhook(body, Headers(body), "").Valid.ShouldBeFalse();
    }

    [Fact]
    public void ASignedButMalformedBodyIsNotUsable()
    {
        const string body = "{ not json";
        _provider.VerifyWebhook(body, Headers(body), TestSecret).Valid.ShouldBeFalse();
    }

    [Fact]
    public async Task TheSameAttemptKeyGivesTheSameProviderReference()
    {
        var request = new AttemptRequest("intent-1", "card", 100, "EGP", "intent-1:attempt:1", "/back");
        var a = await _provider.CreateAttemptAsync(request, TestSecret, TestContext.Current.CancellationToken);
        var b = await _provider.CreateAttemptAsync(request, TestSecret, TestContext.Current.CancellationToken);
        a.ProviderRef.ShouldBe(b.ProviderRef);
        a.RedirectUrl.ShouldNotBeNull();
    }

    [Fact]
    public async Task AFawryStyleAttemptGivesAVoucherWithAnExpiryNotARedirect()
    {
        var start = await _provider.CreateAttemptAsync(new AttemptRequest("i", "fawry", 100, "EGP", "k", "/back"), TestSecret, TestContext.Current.CancellationToken);
        start.VoucherRef.ShouldNotBeNull();
        start.VoucherExpiresAt.ShouldNotBeNull();
        start.RedirectUrl.ShouldBeNull();
    }
}
