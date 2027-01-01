using System.Text;
using Teddy.Domain.Refusals;

namespace Teddy.Ui.Shell;

/// <summary>
/// Easy math typed in an amount field (#224): amounts joined by + − × ÷ ("*", "/" and a keyboard's "-" too), each kept
/// tidy as it is typed (<see cref="MoneyText"/>): "45.000 + 12.500 × 2", 70.000. × and ÷ go before + and −. A result is
/// rounded to the peso, half away from zero (the user's choice); an amount alone keeps its centavos. An operator with no
/// amount after it yet, and a ÷ 0, wait: they don't count. Of two operators in a row, the last stays. In a field that
/// takes a sign, a minus before the first amount is its sign; after an amount, a minus always subtracts.
/// </summary>
public static class MoneySum
{
    /// <summary>The operators as the field shows them.</summary>
    public const string Operators = "+−×÷";

    // What a result too large to hold reads as: far past the largest amount, so its rule says so, and small enough for
    // a form to add to it.
    private const decimal TooLarge = 1e20m;

    /// <summary>What the field shows for what was typed, the amount it comes to (null when empty), and whether it is a sum.</summary>
    /// <param name="typed">The field's text after the keystroke.</param>
    /// <param name="withSign">Whether the field takes a sign.</param>
    /// <param name="before">The tidy text before the keystroke: a digit typed in front of its minus leaves the sign in front.</param>
    public static (string Text, decimal? Value, bool IsSum) Tidy(string? typed, bool withSign = false, string before = "")
    {
        typed ??= "";
        if (withSign && before.StartsWith('-') && typed.EndsWith(before, StringComparison.Ordinal))
        {
            typed = $"-{typed[..^before.Length]}{before[1..]}";
        }

        var (negative, amounts, operators) = Split(typed);
        var tidy = amounts.ConvertAll(MoneyText.Tidy);
        var text = new StringBuilder(withSign && negative ? "-" : "").Append(tidy[0].Text);
        for (var i = 0; i < operators.Count; i++)
        {
            text.Append(' ').Append(operators[i]);
            if (tidy[i + 1].Text is { Length: > 0 } next)
            {
                text.Append(' ').Append(next);
            }
        }

        var first = withSign && negative ? -tidy[0].Value : tidy[0].Value;
        return (text.ToString(), first is { } start ? Result(start, operators, tidy) : null, operators.Count > 0);
    }

    // The amounts between the operators (one more than them; the last may be empty), and whether a minus leads them all.
    private static (bool Negative, List<string> Amounts, List<char> Operators) Split(string typed)
    {
        var negative = false;
        List<string> amounts = [""];
        List<char> operators = [];
        foreach (var c in typed)
        {
            if (Operator(c) is not { } op)
            {
                amounts[^1] += c;
            }
            else if (MoneyText.Tidy(amounts[^1]).Value is not null)
            {
                operators.Add(op);
                amounts.Add("");
            }
            else if (operators.Count > 0)
            {
                operators[^1] = op;
            }
            else
            {
                negative |= op == '−';
            }
        }

        return (negative, amounts, operators);
    }

    private static char? Operator(char c) => c switch
    {
        '-' => '−',
        '*' => '×',
        '/' => '÷',
        _ when Operators.Contains(c, StringComparison.Ordinal) => c,
        _ => null,
    };

    private static decimal Result(decimal first, List<char> operators, List<(string Text, decimal? Value)> amounts)
    {
        var (total, term, alone) = (0m, first, true);
        try
        {
            for (var i = 0; i < operators.Count; i++)
            {
                if (amounts[i + 1].Value is not { } next || (operators[i], next) is ('÷', 0m))
                {
                    continue;
                }

                alone = false;
                (total, term) = operators[i] switch
                {
                    '×' => (total, term * next),
                    '÷' => (total, term / next),
                    '+' => (total + term, next),
                    _ => (total + term, -next),
                };
            }

            return alone ? first : Math.Clamp(decimal.Round(total + term, MidpointRounding.AwayFromZero), -TooLarge, TooLarge);
        }
        catch (OverflowException)
        {
            return TooLarge;
        }
    }
}
