using Teddy.Domain.Refusals;
using Teddy.Domain.Wealth;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Wealth;

/// <summary>
/// How an account's records' rules and refusals read (D35, in Spanish, D28): the form's own checks and the server's
/// refusals say the same, for an account's page and «Actualizar saldos» (#181) alike.
/// </summary>
public static class RecordTexts
{
    /// <summary>«Actualizar saldos»: a contribution larger than the value today, its value before below 0 (<see cref="AccountRules.IsValueBefore"/>).</summary>
    public const string ContributionOverValue = "El aporte no puede ser mayor que el valor de hoy.";

    /// <summary>«Actualizar saldos»: a contribution typed for an account whose value today isn't.</summary>
    public const string ValueMissing = "Escribe el valor de hoy.";

    /// <summary>A record's value (<see cref="AccountRules.ValueBefore"/>).</summary>
    public const string ValueBefore = "Un valor es 0 o más. " + RuleTexts.Amount;

    /// <summary>What is wrong with a value typed, if anything (below 0: a sum's result, #224).</summary>
    public static string? ValueProblem(decimal? typed) => typed switch
    {
        { } value when !Amounts.IsValid(value) => RuleTexts.Amount,
        { } value when !AccountRules.IsValueBefore(value) => ValueBefore,
        _ => null,
    };

    /// <summary>A withdrawal (<see cref="AccountRules.TakesOutNoMore"/>).</summary>
    public const string Withdrawal = "No se puede retirar más de lo que había.";

    /// <summary>A contribution on an account no longer followed (<see cref="AccountRules.MayContribute"/>).</summary>
    public const string NotFollowed = "Esta cuenta ya no sigue su rentabilidad: deja el aporte que tenía, o bórralo.";

    /// <summary>The server's refusal of a contribution, either rule (<see cref="AccountRules.Contribution"/>).</summary>
    public const string Contribution = "Solo una cuenta que sigue su rentabilidad recibe aportes. " + Withdrawal + " " + RuleTexts.Amount;

    /// <summary>A second record on an account's day.</summary>
    public const string DayTaken = "Esta cuenta ya tiene un registro ese día: elige otro día, o edita ese registro.";

    /// <summary>A record already saved under its id with other values (a retry after changing them).</summary>
    public const string AlreadySaved = "Este registro ya se había guardado, sin tus últimos cambios. Búscalo en la lista para editarlo.";

    /// <summary>An archived account's records.</summary>
    public const string Archived = "Esta cuenta se archivó: restáurala para cambiar sus registros.";
}
