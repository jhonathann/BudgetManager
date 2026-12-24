namespace BudgetManager.Ui.Updates;

/// <summary>
/// An app that installs its own updates (D13, D33: the Android app), for <see cref="UpdateBar"/>. Android installs one
/// only with the same signing key, and only after the user confirms it.
/// </summary>
public interface IAppInstaller
{
    /// <summary>The installed version, X.Y.Z.</summary>
    string InstalledVersion { get; }

    /// <summary>Whether the phone lets this app open its installer (its «install unknown apps» setting).</summary>
    bool MayInstall { get; }

    /// <summary>Opens the phone's setting that lets this app install its updates.</summary>
    void AskToInstall();

    /// <summary>Hands the downloaded APK to the phone's installer, which asks the user to confirm.</summary>
    Task InstallAsync(Stream apk, CancellationToken cancellationToken);
}
