using System.Net;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Movements;

/// <summary>How movements' rules and refusals read on screen, in Spanish (D28).</summary>
public static class MovementLabels
{
    /// <summary>
    /// The rule for the amount typed (<see cref="MovementAmounts"/>): typed without a sign, since some phone
    /// keyboards have no minus key; "Devolución" makes it a refund.
    /// </summary>
    public const string AmountRule = "Mayor que 0 (para una devolución, elige «Devolución»). " + RuleTexts.Amount;

    /// <summary>The rule for the merchant (<see cref="Notes"/>).</summary>
    public static readonly string MerchantRule = RuleTexts.NoteRule("El comercio");

    /// <summary>The new movement's id, as on the wire: a 409 there means it was saved already (#24).</summary>
    public static readonly string IdField = Field(nameof(MovementRequest.Id));

    /// <summary>What a refusal about a field means, by status and field (as on the wire).</summary>
    public static readonly IReadOnlyDictionary<(HttpStatusCode, string), string> FieldTexts = new Dictionary<(HttpStatusCode, string), string>
    {
        [(HttpStatusCode.BadRequest, Field(nameof(MovementRequest.Amount)))] = AmountRule,
        [(HttpStatusCode.BadRequest, Field(nameof(MovementRequest.OccurredOn)))] = RuleTexts.Date,
        [(HttpStatusCode.BadRequest, Field(nameof(MovementRequest.Merchant)))] = MerchantRule,
        [(HttpStatusCode.BadRequest, Field(nameof(MovementRequest.Note)))] = RuleTexts.Note,
        [(HttpStatusCode.Conflict, Field(nameof(MovementRequest.RubroId)))] = "Ese rubro se archivó mientras tanto: elige otro.",
        // A save that got no answer had worked, and what was typed changed before trying again (#24).
        [(HttpStatusCode.Conflict, IdField)] = "Este movimiento ya se había guardado, sin tus últimos cambios. Búscalo en la lista para editarlo.",
    };

    /// <summary>The texts for a refused new movement (the form's, and the outbox's when it sends one later).</summary>
    public static readonly ChangeTexts AddTexts = Texts(
        "No se pudo agregar el movimiento.",
        conflict: "El movimiento se eliminó mientras se guardaba. Revisa la lista y vuelve a agregarlo si hace falta.");

    /// <summary>Why a movement kept on the device isn't sent: someone else logged it here (D6).</summary>
    public const string LoggedByOther = "Lo registró otra persona en este dispositivo.";

    /// <summary>Why a movement kept on the device waits: the server answered its sends with an error, again and again (D6).</summary>
    public const string NotTaken = "El servidor no lo aceptó. Corrígelo o descártalo.";

    /// <summary>The texts for a refused change to movements.</summary>
    public static ChangeTexts Texts(string failure, string? conflict = null) => new(failure, "No puedes cambiar los movimientos.", FieldTexts, conflict);

    private static string Field(string property) => ContractJson.FieldName(property);
}
