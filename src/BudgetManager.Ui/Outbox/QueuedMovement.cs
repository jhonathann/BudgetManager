using BudgetManager.Contracts.Movements;

namespace BudgetManager.Ui.Outbox;

/// <summary>
/// A new movement saved on the device while the server couldn't be reached (D6, #110), to be sent later: the request as
/// the form made it (its <see cref="MovementRequest.Id"/> the app's own, so sending it again saves it once), who logged it,
/// and when. <see cref="Problem"/> is set when the server refused it: it then waits to be corrected or discarded.
/// </summary>
public sealed record QueuedMovement(MovementRequest Request, Guid MemberId, DateTimeOffset QueuedAt, string? Problem = null)
{
    public Guid Id => Request.Id!.Value;

    /// <summary>Whether it is still to be sent (not refused).</summary>
    public bool Waiting => Problem is null;
}
