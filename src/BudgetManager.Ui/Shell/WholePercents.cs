using BudgetManager.Domain.Rounding;

namespace BudgetManager.Ui.Shell;

/// <summary>
/// Shares of a whole as whole percentages that add up to exactly 100 (#91: each person's share of the month's income).
/// The points left by rounding are shared as <see cref="WholeParts"/> says. Only a sole share reads 100 %: one above 0 that comes to 0 % reads «&lt; 1 %», and one beside others that
/// comes to 100 % reads «&gt; 99 %» (<see cref="Text"/>).
/// </summary>
public static class WholePercents
{
    /// <summary>Each amount's share of their sum, in whole percent; all 0 when the sum isn't above 0.</summary>
    public static int[] Of(IReadOnlyList<decimal> amounts)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return [.. WholeParts.Of(100m, amounts).Select(p => (int)p)];
    }

    /// <summary>
    /// How a share of <paramref name="whole"/> reads: "35 %"; "&lt; 1 %" for one above 0 that comes to 0 %; "&gt; 99 %" for
    /// one that comes to 100 % beside others.
    /// </summary>
    public static string Text(int percent, decimal amount, decimal whole) => percent switch
    {
        0 when amount > 0 => "<\u00A01\u00A0%",
        100 when amount < whole => ">\u00A099\u00A0%",
        _ => $"{percent}\u00A0%",
    };
}
