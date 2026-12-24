namespace BudgetManager.Ui.Updates;

/// <summary>
/// An app that installs its own updates (D13, D33: the Android app), for <see cref="UpdateBar"/>. Android installs one
/// only after the user confirms it.
/// </summary>
public interface IAppInstaller
{
    /// <summary>The installed version, X.Y.Z.</summary>
    string InstalledVersion { get; }

    /// <summary>Whether the phone lets this app open its installer (its «install unknown apps» setting).</summary>
    bool MayInstall { get; }

    /// <summary>Opens the phone's setting that lets this app install its updates.</summary>
    void AskToInstall();

    /// <summary>A new, empty file for the downloaded APK, in the app's own storage (the last one's is written over).</summary>
    Stream CreateDownload();

    /// <summary>
    /// Hands the downloaded file to the phone's installer, which asks the user to confirm, once it has checked it is this
    /// app, signed with the same key as the installed one, and newer: otherwise it deletes it and throws
    /// <see cref="InvalidDataException"/>. Any other failure throws <see cref="IOException"/>.
    /// </summary>
    Task InstallAsync(CancellationToken cancellationToken);
}
