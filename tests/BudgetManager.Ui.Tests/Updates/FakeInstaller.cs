using BudgetManager.Ui.Updates;

namespace BudgetManager.Ui.Tests.Updates;

/// <summary>The phone's installer, as the screens see it: what was handed to it, and whether it may install.</summary>
internal sealed class FakeInstaller : IAppInstaller
{
    public string InstalledVersion { get; set; } = "0.1.0";

    public bool MayInstall { get; set; } = true;

    public int Asked { get; private set; }

    /// <summary>Each APK handed over, read as text.</summary>
    public List<string> Installed { get; } = [];

    /// <summary>Thrown when an APK is handed over (the phone's storage full, say).</summary>
    public Exception? Fails { get; set; }

    public void AskToInstall() => Asked++;

    public async Task InstallAsync(Stream apk, CancellationToken cancellationToken)
    {
        if (Fails is not null)
        {
            throw Fails;
        }

        using var reader = new StreamReader(apk);
        Installed.Add(await reader.ReadToEndAsync(cancellationToken));
    }
}
