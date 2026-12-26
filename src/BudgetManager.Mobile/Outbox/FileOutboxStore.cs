using System.Diagnostics.CodeAnalysis;
using BudgetManager.Mobile.Storage;
using BudgetManager.Ui.Outbox;

namespace BudgetManager.Mobile.Outbox;

/// <summary>
/// The Android app's outbox store (D6, #110): one durable file in the app's private folder (<see cref="DurableTextFile"/>).
/// One process holds it, and <see cref="MovementOutbox"/> already sends one at a time, so the send turn is always free.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's file system: tried on the phone (docs/development.md); what the queue means and its failures are MovementOutbox's, tested in BudgetManager.Ui.Tests.")]
internal sealed class FileOutboxStore() : DurableTextFile("outbox", "The outbox's file couldn't be kept."), IOutboxStore
{
    public async Task<bool> TrySendTurnAsync(Func<Task> send)
    {
        ArgumentNullException.ThrowIfNull(send);
        await send();
        return true;
    }
}
