using System.Globalization;
using System.Text;
using BudgetManager.Domain.Refusals;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// An amount as it is typed (#91): kept tidy while typing, the Colombian way ("1.250.000,5"). Only digits and one
/// decimal comma are kept, at most two digits after it; dots are thousands separators, added as the digits come
/// (one typed is dropped, so "1250.5" reads 12.505, as the field's preview shows before saving). No sign, unless the
/// field takes one (a category's opening balance, which may be negative): then a "-" typed first makes it negative.
/// Otherwise the form says which way it goes (a purchase or a refund). Past <see cref="MaxWholeDigits"/> whole digits, more are ignored: that is
/// already above the largest amount (the rule still says so), and the number stays one a decimal holds.
/// </summary>
public static class MoneyText
{
    /// <summary>The most whole digits kept: one more than the largest amount has (13), so its rule can still show.</summary>
    public static readonly int MaxWholeDigits = decimal.Truncate(Amounts.Largest).ToString(CultureInfo.InvariantCulture).Length + 1;

    /// <summary>
    /// What a field that takes a sign shows for what was typed, and the amount it holds: a "-" (or "−") typed first
    /// stays first and makes the amount negative; then as <see cref="Tidy(string?)"/>.
    /// </summary>
    public static (string Text, decimal? Value) Tidy(string? typed, bool withSign)
    {
        var rest = (typed ?? "").TrimStart();
        if (!withSign || rest is not ['-' or '−', ..])
        {
            return Tidy(typed);
        }

        var (text, value) = Tidy(rest[1..]);
        return ("-" + text, -value);
    }

    /// <summary>What the field shows for what was typed, and the amount it holds (null when empty).</summary>
    public static (string Text, decimal? Value) Tidy(string? typed)
    {
        var whole = new StringBuilder(); // without leading zeros
        var zero = false; // a zero was typed in front (it shows as "0")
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
                    if (c == '0' && whole.Length == 0)
                    {
                        zero = true;
                    }
                    else if (whole.Length < MaxWholeDigits)
                    {
                        whole.Append(c);
                    }
                }
                else if (cents.Length < 2)
                {
                    cents.Append(c);
                }
            }
        }

        if (whole.Length == 0 && !zero && !comma)
        {
            return ("", null);
        }

        var units = whole.Length == 0 ? 0 : decimal.Parse(whole.ToString(), CultureInfo.InvariantCulture);
        var text = units.ToString("N0", Formats.Spanish) + (comma ? $",{cents}" : "");
        var value = units + (cents.Length == 0 ? 0 : decimal.Parse(cents.ToString(), CultureInfo.InvariantCulture) / (cents.Length == 1 ? 10m : 100m));
        return (text, value);
    }

    /// <summary>How an amount starts in a field that takes a sign: as it would be typed ("-1.250.000,5").</summary>
    public static string Of(decimal? amount, bool withSign) => withSign && amount is { } value && value < 0 ? "-" + Of(-value) : Of(amount);

    /// <summary>How an amount starts in the field: as it would be typed ("1.250.000,5"; a sign is dropped, as typing one is).</summary>
    public static string Of(decimal? amount) =>
        amount is { } value ? Tidy(value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')).Text : "";
}
