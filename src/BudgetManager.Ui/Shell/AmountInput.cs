using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>What every amount field shares: the phone keyboard, the text for what can't be read, and the preview.</summary>
public static class AmountInput
{
    /// <summary>A phone keyboard with the decimal comma.</summary>
    public static readonly InputMode Keyboard = InputMode.@decimal;

    /// <summary>When what was typed isn't a number (Colombian format: a dot separates thousands).</summary>
    public const string NotANumber = "Escribe un número, por ejemplo 1.250,50.";

    /// <summary>
    /// The error for an amount field that holds no amount (empty, or text that can't be read): none when it is empty,
    /// since the form just can't be saved yet; <see cref="NotANumber"/> otherwise. The same in every number field.
    /// </summary>
    /// <param name="text">What is typed in the field.</param>
    public static string? Unreadable(string? text) => string.IsNullOrWhiteSpace(text) ? null : NotANumber;

    /// <summary>The amount as it will be saved ("Se guardará: $ 1.250,50."), so a misread one shows before it is saved.</summary>
    public static string Preview(decimal? amount) => amount is { } value ? $"Se guardará: {Formats.ExactMoney(value)}." : "";
}
