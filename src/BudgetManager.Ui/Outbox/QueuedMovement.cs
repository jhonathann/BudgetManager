using System.Net;
using System.Text.Json.Serialization;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Refusals;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Outbox;

/// <summary>Why a movement kept on the device waits instead of being sent (D6).</summary>
public enum ParkReason
{
    /// <summary>The server refused it (its answer kept: <see cref="QueuedMovement.RefusedStatus"/>, <see cref="QueuedMovement.RefusedField"/>).</summary>
    Refused,

    /// <summary>A 409 at its id: saved before, with other values.</summary>
    SavedBefore,

    /// <summary>The server answered its sends with an error, again and again.</summary>
    NotTaken,

    /// <summary>Logged by someone else on this device.</summary>
    LoggedByOther,
}

/// <summary>
/// A new movement kept on the device while the server couldn't be reached (D6, #110), to be sent later: its values as
/// the server will keep them (merchant and note cleaned by its rule, so the one saved is recognised), its <see cref="Id"/>
/// the app's own (sending it again saves it once), who logged it, and when. This is also how the device stores it
/// (<see cref="MovementOutbox"/>: its format, pinned by a test): why it waits is kept as a reason, not its text, so the
/// wording can change. <see cref="Failures"/> counts the sends in a row the server answered with an error.
/// </summary>
public sealed record QueuedMovement(
    Guid Id, Guid RubroId, DateOnly OccurredOn, decimal Amount, string? Merchant, string? Note, Guid MemberId, DateTimeOffset QueuedAt,
    ParkReason? Parked = null, int? RefusedStatus = null, string? RefusedField = null, int Failures = 0)
{
    /// <summary>Whether it is still to be sent.</summary>
    [JsonIgnore]
    public bool Waiting => Parked is null;

    /// <summary>Whether, waiting, it can be corrected (sent again with other values); otherwise only discarded.</summary>
    [JsonIgnore]
    public bool Correctable => Parked is ParkReason.Refused or ParkReason.NotTaken;

    /// <summary>Why it waits, in Spanish (null while it is still to be sent).</summary>
    [JsonIgnore]
    public string? Problem
    {
        get
        {
            if (Parked is not { } reason)
            {
                return null;
            }

            if (reason == ParkReason.Refused)
            {
                return Refusal.Explain(new ApiResult((HttpStatusCode?)RefusedStatus, RefusedField), MovementLabels.AddTexts).Message;
            }

            if (reason == ParkReason.SavedBefore)
            {
                return MovementLabels.FieldTexts[(HttpStatusCode.Conflict, MovementLabels.IdField)];
            }

            return reason == ParkReason.NotTaken ? MovementLabels.NotTaken : MovementLabels.LoggedByOther;
        }
    }

    /// <summary>The request that sends it.</summary>
    [JsonIgnore]
    public MovementRequest Request => new(Id, RubroId, OccurredOn, Amount, Merchant, Note);

    /// <summary>A new movement from the form's request (complete: the form sends only what it checked).</summary>
    public static QueuedMovement From(MovementRequest request, Guid member, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(request.Id!.Value, request.RubroId!.Value, request.OccurredOn!.Value, request.Amount!.Value, Clean(request.Merchant), Clean(request.Note), member, at);
    }

    /// <summary>Whether <paramref name="saved"/> is this movement, saved as it is kept (its answer lost, or not yet taken out).</summary>
    public bool IsSavedAs(MovementResponse saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return saved.Id == Id && saved.RubroId == RubroId && saved.OccurredOn == OccurredOn && saved.Amount == Amount
            && saved.Merchant == Merchant && saved.Note == Note;
    }

    /// <summary>Whether it holds everything a stored one must (a queue with one that doesn't isn't one this app wrote).</summary>
    internal bool Complete => Id != Guid.Empty && RubroId != Guid.Empty && MemberId != Guid.Empty && OccurredOn != default && QueuedAt != default;

    // As the server keeps it (Notes: trimmed, none when empty); one it would refuse is kept as typed, for it to say so.
    private static string? Clean(string? note)
    {
        try
        {
            return Notes.Valid(note, "");
        }
        catch (InvalidValueException)
        {
            return note;
        }
    }
}
