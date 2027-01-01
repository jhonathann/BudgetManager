using System.Text;

namespace Teddy.Ui.Shell;

/// <summary>
/// Easy math typed in an amount field (#224): amounts joined by + − × ÷ ("*", "/" and a keyboard's "-" too), each kept
/// tidy as it is typed (<see cref="MoneyText"/>): "45.000 + 12.500 × 2", 70.000. × and ÷ go before + and −. A result is
/// rounded to the peso, half away from zero (the user's choice); an amount alone keeps its centavos. An operator with no
/// amount after it yet, and a ÷ 0, wait: they don't count. An operator typed beside another takes its place (of two pasted
/// in a row, the last stays). An amount deleted from a sum leaves its place empty, both operators kept, to type another
/// ("45.000 + × 2"); while empty, it and what it is multiplied or divided by don't count. In a field that takes a sign, a
/// minus before the first amount is its sign; after an amount, a minus always subtracts.
/// </summary>
public static class MoneySum
{
    // What a result too large to hold reads as: far past the largest amount, so its rule says so, and small enough for
    // a form to add to it.
    private static readonly decimal TooLarge = 1e20m;

    /// <summary>What the field shows for what was typed, the amount it comes to (null when empty), and whether it is a sum.</summary>
    /// <param name="typed">The field's text after the keystroke.</param>
    /// <param name="withSign">Whether the field takes a sign.</param>
    /// <param name="before">The tidy text before the keystroke, which says what was just typed: a digit in front of the sign leaves the sign in front, an operator takes the place of the one beside it, and a deleted amount leaves its operators.</param>
    public static (string Text, decimal? Value, bool IsSum) Tidy(string? typed, bool withSign = false, string before = "")
    {
        var (negative, amounts, operators) = Split(typed ?? "", before);
        var tidy = amounts.ConvertAll(MoneyText.Tidy);
        var text = new StringBuilder(withSign && negative ? "-" : "").Append(tidy[0].Text);
        for (var i = 0; i < operators.Count; i++)
        {
            text.Append(text.Length > 0 ? " " : "").Append(operators[i]);
            if (tidy[i + 1].Text is { Length: > 0 } next)
            {
                text.Append(' ').Append(next);
            }
        }

        var first = withSign && negative ? -tidy[0].Value : tidy[0].Value;
        return (text.ToString(), Result(first, operators, tidy), operators.Count > 0);
    }

    // Where in the text what was just typed is: one character, or none after deleting. More at once is a paste, read whole.
    private static (int Start, int End) JustTyped(string typed, string before)
    {
        var start = typed.Zip(before).TakeWhile(pair => pair.First == pair.Second).Count();
        var end = typed.Length;
        for (var last = before.Length; end > start && last > start && typed[end - 1] == before[last - 1]; last--)
        {
            end--;
        }

        return end - start > 1 ? (0, typed.Length) : (start, end);
    }

    // The amounts between the operators (one more than them; the last, and a deleted one, are empty), and whether a minus
    // leads them all. money.js's caretIn counts on how the operators are kept here: they change together.
    private static (bool Negative, List<string> Amounts, List<char> Operators) Split(string typed, string before)
    {
        var (start, end) = JustTyped(typed, before);
        var negative = false;
        List<string> amounts = [];
        List<char> operators = [];
        var amount = new StringBuilder();
        var begun = false; // it has a digit or a comma: an amount, for MoneyText
        char? front = null; // an operator just typed before any amount
        var lastIsNew = false; // the last operator was just typed
        for (var i = 0; i < typed.Length; i++)
        {
            var isNew = i >= start && i < end;
            if (Operator(typed[i]) is not { } op)
            {
                amount.Append(typed[i]);
                begun |= typed[i] == ',' || char.IsAsciiDigit(typed[i]);
            }
            else if (!isNew && typed[i] == '-')
            {
                negative = true; // the sign the field shows (its operator is '−'), even with a digit just typed in front of it
            }
            else if (begun)
            {
                Add(op, isNew);
            }
            else if (operators.Count == 0 && isNew)
            {
                front = front is '−' ? front : op;
            }
            else if (operators.Count == 0)
            {
                Add(front ?? op, front is not null); // the first amount was deleted
                front = null;
            }
            else if (isNew)
            {
                (operators[^1], lastIsNew) = (op, true);
            }
            else if (!lastIsNew)
            {
                Add(op, isNew: false); // the amount between them was deleted
            }
        }

        amounts.Add(amount.ToString());
        return (negative || front is '−', amounts, operators);

        void Add(char op, bool isNew)
        {
            operators.Add(op);
            amounts.Add(amount.ToString());
            amount.Clear();
            (begun, lastIsNew) = (false, isNew);
        }
    }

    private static char? Operator(char c) => c switch
    {
        '-' => '−',
        '*' => '×',
        '/' => '÷',
        '+' or '−' or '×' or '÷' => c,
        _ => null,
    };

    private static decimal? Result(decimal? first, List<char> operators, List<(string Text, decimal? Value)> amounts)
    {
        var (total, term, alone) = (0m, first ?? 0m, true);
        var missing = first is null; // an amount to multiply or divide isn't there: up to the next + or −, nothing counts
        try
        {
            for (var i = 0; i < operators.Count; i++)
            {
                if (amounts[i + 1].Value is not { } next)
                {
                    missing = true;
                    continue;
                }

                if (operators[i] is '×' or '÷' && (missing || (operators[i], next) is ('÷', 0m)))
                {
                    continue;
                }

                (missing, alone) = (false, false);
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
