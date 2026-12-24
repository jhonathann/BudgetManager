using BudgetManager.Ui.Updates;

namespace BudgetManager.Ui.Tests.Updates;

/// <summary>The phone's installer, as the screens see it: what was handed to it, and whether it may install.</summary>
internal sealed class FakeInstaller : IAppInstaller
{
    private byte[]? _download;

    public string InstalledVersion { get; set; } = "0.1.0";

    public bool MayInstall { get; set; } = true;

    public int Asked { get; private set; }

    /// <summary>What the download wrote to its file (read as text, once the file is closed).</summary>
    public string? Downloaded => _download is null ? null : System.Text.Encoding.UTF8.GetString(_download);

    /// <summary>Each APK handed to the installer, read as text.</summary>
    public List<string> Installed { get; } = [];

    /// <summary>Thrown when the APK is handed over (not this app, say, or the phone's storage full).</summary>
    public Exception? Fails { get; set; }

    public void AskToInstall() => Asked++;

    public Stream CreateDownload() => new File(this);

    public Task InstallAsync(CancellationToken cancellationToken)
    {
        if (Fails is not null)
        {
            throw Fails;
        }

        Installed.Add(Downloaded!);
        return Task.CompletedTask;
    }

    // The APK's file: what was written is kept when it's closed, as a file's would be.
    private sealed class File(FakeInstaller owner) : MemoryStream
    {
        protected override void Dispose(bool disposing)
        {
            owner._download = ToArray();
            base.Dispose(disposing);
        }
    }
}
