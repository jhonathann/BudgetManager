using BudgetManager.Ui.Capture;

namespace BudgetManager.Ui.Tests.Capture;

/// <summary>
/// The Android app's capture device, for the tests: access given or not, the samples saved (named as the phone would,
/// «… (1)»), a save that fails or is held, and the deletes asked for (all, or older than a time) and whether they fail.
/// </summary>
internal sealed class FakeCaptureDevice : ICaptureDevice
{
    public bool Available => true;

    public bool HasAccess { get; set; }

    public int Asked { get; private set; }

    /// <summary>The samples saved to Downloads.</summary>
    public List<MaskedSamples> Saved { get; } = [];

    public bool SaveFails { get; set; }

    /// <summary>Holds a save until completed (to see the screen while it saves).</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>The deletes asked for: null for all of them, else the time before which.</summary>
    public List<DateTimeOffset?> Forgot { get; } = [];

    public bool ForgetFails { get; set; }

    /// <summary>Holds a delete until completed (to see what happens meanwhile).</summary>
    public TaskCompletionSource? ForgetHold { get; set; }

    public void AskForAccess() => Asked++;

    public async Task<string?> SaveSamplesAsync(MaskedSamples samples)
    {
        if (Hold is { } hold)
        {
            await hold.Task;
        }

        if (SaveFails)
        {
            return null;
        }

        Saved.Add(samples);
        return samples.FileName.Replace(".jsonl", " (1).jsonl", StringComparison.Ordinal); // as the phone named it
    }

    public async Task<bool> ForgetSamplesAsync(DateTimeOffset? olderThan)
    {
        Forgot.Add(olderThan);
        if (ForgetHold is { } hold)
        {
            await hold.Task;
        }

        return !ForgetFails;
    }
}
