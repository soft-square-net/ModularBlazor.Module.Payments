using System.Reflection;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Architecture;

/// <summary>
/// The module must never hold card numbers, expiry or CVV (PCI DSS SAQ A). These tests fail the build if a model, a DTO or a
/// message gets a property that looks like card data, or if a secret can reach a printed (logged) message.
/// </summary>
public partial class NoCardDataTests
{
    [GeneratedRegex("(^|[^a-z])(pan|cardnumber|card_number|cvv|cvc|cvv2|securitycode|cardexpiry|expirymonth|expiryyear|track1|track2)([^a-z]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex CardLike();

    [Fact]
    public void NoModelOrMessageHasAPropertyThatCouldHoldCardData()
    {
        var types = typeof(PaymentIntent).Assembly.GetTypes().Concat(typeof(IntentDto).Assembly.GetTypes());
        var offenders = types
            .SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(p => $"{t.Name}.{p.Name}"))
            .Where(name => CardLike().IsMatch(name.Split('.')[1]))
            .ToList();
        offenders.ShouldBeEmpty("These look like card data. Store a provider token and the last four only.");
    }

    [Fact]
    public void ASecretOrAProviderBodyNeverShowsInAPrintedCommand()
    {
        const string secret = "sk_test_NOT_A_REAL_KEY_123456";
        var put = new PutProviderAccountCommand("fake", false, true, ["card"], secret).ToString();
        var hook = new ProcessWebhookCommand("fake", "BODY-" + secret, new Dictionary<string, string> { ["x-fake-signature"] = secret }).ToString();

        put.ShouldNotContain(secret);
        hook.ShouldNotContain(secret);
        hook.ShouldNotContain("BODY-");
    }

    [Fact]
    public void ProviderAccountDtoCarriesNoSecretProperty() =>
        typeof(ProviderAccountDto).GetProperties().Select(p => p.Name).ShouldNotContain(n => n.Contains("Secret") && n != "HasSecret" && n != "SecretHint");
}
