using soft.square.net.Module.Payments;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

/// <summary>Amounts and digits as people read them. Right-to-left order itself is checked in a browser.</summary>
public class PaymentFormatTests
{
    [Theory]
    [InlineData(6837, "EGP", false, "68.37 EGP")]
    [InlineData(5, "EGP", false, "0.05 EGP")]
    [InlineData(123456789, "USD", false, "1,234,567.89 USD")]
    [InlineData(-250, "EGP", false, "-2.50 EGP")]
    public void EnglishShowsWesternDigitsToTwoDecimals(long minor, string currency, bool arabic, string expected) =>
        PaymentFormat.Money(minor, currency, arabic).ShouldBe(expected);

    [Fact]
    public void ArabicShowsArabicIndicDigitsTheArabicSeparatorsAndTheArabicCurrencyName() =>
        PaymentFormat.Money(123456, "EGP", true).ShouldBe("١٬٢٣٤٫٥٦ ج.م");

    [Fact]
    public void DigitsLeaveOtherCharactersAlone()
    {
        PaymentFormat.Digits("R-2026-000042", true).ShouldBe("R-٢٠٢٦-٠٠٠٠٤٢");
        PaymentFormat.Digits("R-2026-000042", false).ShouldBe("R-2026-000042");
    }

    [Fact]
    public void TheLargestAmountDoesNotOverflow() =>
        PaymentFormat.Money(long.MinValue + 1, "EGP", false).ShouldStartWith("-");
}
