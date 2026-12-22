using System.Globalization;
using System.Text;

namespace soft.square.net.Module.Payments;

/// <summary>
/// How amounts and numbers are shown. Money is kept as integer minor units; the text is built from digits, never from a
/// floating point number, so the receipt and the provider amount agree to the piaster. Arabic shows Arabic-Indic digits
/// (٠-٩), the Arabic decimal separator and the currency's Arabic name; numbers that are read or copied (a Fawry reference,
/// a receipt number) are shown by the page inside a left-to-right element.
/// </summary>
public static class PaymentFormat
{
    private static readonly Dictionary<string, (string Ar, string En)> Names = new()
    {
        ["EGP"] = ("ج.م", "EGP"), ["USD"] = ("دولار", "USD"), ["EUR"] = ("يورو", "EUR"), ["SAR"] = ("ر.س", "SAR"), ["AED"] = ("د.إ", "AED")
    };

    public static string Money(long minor, string currency, bool arabic)
    {
        var negative = minor < 0;
        var abs = (ulong)Math.Abs((decimal)minor);
        var whole = (abs / 100).ToString("N0", CultureInfo.InvariantCulture); // 1,234
        var cents = (abs % 100).ToString("00", CultureInfo.InvariantCulture);
        var name = Names.TryGetValue(currency, out var n) ? (arabic ? n.Ar : n.En) : currency;
        if (!arabic) return $"{(negative ? "-" : "")}{whole}.{cents} {name}";
        // Arabic: thousands "٬", decimal "٫", digits ٠-٩; the minus sign goes first.
        var text = Digits(whole.Replace(",", "٬") + "٫" + cents, true);
        return $"{(negative ? "-" : "")}{text} {name}";
    }

    /// <summary>Western digits to Arabic-Indic digits when <paramref name="arabic"/>; anything else unchanged.</summary>
    public static string Digits(string text, bool arabic)
    {
        if (!arabic) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text) sb.Append(c is >= '0' and <= '9' ? (char)('٠' + (c - '0')) : c);
        return sb.ToString();
    }
}
