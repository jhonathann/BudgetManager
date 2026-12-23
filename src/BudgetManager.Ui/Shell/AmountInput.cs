using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>What every amount field shares (all typed tidy, MoneyField, since #91): the phone keyboard and the preview.</summary>
public static class AmountInput
{
    /// <summary>A phone keyboard with the decimal comma.</summary>
    public static readonly InputMode Keyboard = InputMode.@decimal;

    /// <summary>The amount as it will be saved ("Se guardará: $ 1.250,50."), so a misread one shows before it is saved.</summary>
    public static string Preview(decimal? amount) => amount is { } value ? $"Se guardará: {Formats.ExactMoney(value)}." : "";
}
