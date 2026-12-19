using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>How movements' rules read on screen, in Spanish (D28).</summary>
public static class MovementLabels
{
    /// <summary>
    /// The rule for the amount typed (<see cref="MovementAmounts"/>): typed without a sign, since some phone
    /// keyboards have no minus key; "Devolución" makes it a refund.
    /// </summary>
    public const string AmountRule = "Mayor que 0 (para una devolución, elige «Devolución»). " + RuleTexts.Amount;

    /// <summary>The rule for the merchant (<see cref="Notes"/>).</summary>
    public static readonly string MerchantRule = $"El comercio tiene hasta {Notes.MaxLength} caracteres, sin caracteres invisibles.";
}
