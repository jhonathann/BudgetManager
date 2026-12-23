using System.Globalization;
using System.Text;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// An amount as it is typed (#91): kept tidy while typing, the Colombian way ("1.250.000,5"). Only digits and one
/// decimal comma are kept, at most two digits after it; dots are thousands separators, added as the digits come
/// (one typed is dropped, so "1250.5" reads 12.505, as the field's preview shows before saving). No sign: the form
/// says whether it is a purchase or a refund.
/// </summary>
public static class MoneyText
{
    /// <summary>What the field shows for what was typed, and the amount it holds (null when empty).</summary>
    public static (string Text, decimal? Value) Tidy(string? typed)
    {
        var whole = new StringBuilder();
        var cents = new StringBuilder();
        var comma = false;
        foreach (var c in typed ?? "")
        {
            if (c == ',' && !comma)
            {
                comma = true;
            }
            else if (char.IsAsciiDigit(c))
            {
                if (!comma)
                {
                    whole.Append(c);
                }
                else if (cents.Length < 2)
                {
                    cents.Append(c);
                }
            }
        }

        var digits = whole.ToString().TrimStart('0');
        if (digits.Length == 0 && !comma && whole.Length == 0)
        {
            return ("", null);
        }

        var units = decimal.Parse(digits.Length == 0 ? "0" : digits, CultureInfo.InvariantCulture);
        var text = units.ToString("N0", Formats.Spanish) + (comma ? $",{cents}" : "");
        var value = units + (cents.Length == 0 ? 0 : decimal.Parse(cents.ToString(), CultureInfo.InvariantCulture) / (cents.Length == 1 ? 10m : 100m));
        return (text, value);
    }

    /// <summary>How an amount starts in the field: as it would be typed ("1.250.000,5"; no sign).</summary>
    public static string Of(decimal? amount) =>
        amount is { } value ? Tidy(Math.Abs(value).ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')).Text : "";
}
