namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

/// <summary>
/// The currencies the module accepts, all with two minor digits for now (EGP first). Money is always an integer in minor
/// units plus a currency code, never a floating point number.
/// </summary>
public static class Currencies
{
    public static IReadOnlyList<string> Supported { get; } = ["EGP", "USD", "EUR", "SAR", "AED"];

    public static bool IsSupported(string? code) => code is not null && Supported.Contains(code, StringComparer.Ordinal);

    /// <summary>The tax of one line, in minor units, rounded half up away from zero: the receipt and the provider amount agree to the piaster.</summary>
    public static long TaxOf(long netMinor, int rateBasisPoints) =>
        (long)Math.Round(netMinor * (decimal)rateBasisPoints / 10_000m, 0, MidpointRounding.AwayFromZero);
}

/// <summary>The payment methods an intent can be paid with. A provider account lists the ones it serves.</summary>
public static class PaymentMethods
{
    public const string Card = "card";
    public const string Meeza = "meeza";
    public const string Fawry = "fawry";
    public const string PayPal = "paypal";
    public const string Bank = "bank";

    public static IReadOnlyList<string> All { get; } = [Card, Meeza, Fawry, PayPal, Bank];
}
