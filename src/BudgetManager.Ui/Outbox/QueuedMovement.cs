using System.Text.Json.Serialization;
using BudgetManager.Contracts.Movements;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// A new movement kept on the device while the server couldn't be reached (D6, #110), to be sent later: its values as
/// the form made them (its <see cref="Id"/> the app's own, so sending it again saves it once), who logged it, and when.
/// This is also how the device stores it (<see cref="MovementOutbox"/>: its format, pinned by a test). When the server
/// didn't take it, <see cref="Problem"/> says why and it waits: to be corrected (<see cref="Correctable"/>) or
/// discarded. <see cref="Failures"/> counts the sends in a row the server answered with an error.
/// </summary>
public sealed record QueuedMovement(
    Guid Id, Guid RubroId, DateOnly OccurredOn, decimal Amount, string? Merchant, string? Note, Guid MemberId, DateTimeOffset QueuedAt,
    string? Problem = null, bool Correctable = true, int Failures = 0)
{
    /// <summary>Whether it is still to be sent.</summary>
    [JsonIgnore]
    public bool Waiting => Problem is null;

    /// <summary>The request that sends it.</summary>
    [JsonIgnore]
    public MovementRequest Request => new(Id, RubroId, OccurredOn, Amount, Merchant, Note);

    /// <summary>A new movement from the form's request (complete: the form sends only what it checked).</summary>
    public static QueuedMovement From(MovementRequest request, Guid member, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new(request.Id!.Value, request.RubroId!.Value, request.OccurredOn!.Value, request.Amount!.Value, request.Merchant, request.Note, member, at);
    }

    /// <summary>Whether it holds everything a stored one must (a queue with one that doesn't isn't one this app wrote).</summary>
    internal bool Complete => Id != Guid.Empty && RubroId != Guid.Empty && MemberId != Guid.Empty && OccurredOn != default && QueuedAt != default;
}
