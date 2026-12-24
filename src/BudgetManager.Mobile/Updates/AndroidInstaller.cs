using System.Diagnostics.CodeAnalysis;
using Android.Content;
using BudgetManager.Ui.Updates;

namespace BudgetManager.Mobile.Updates;

/// <summary>
/// Installs Teddy's updates on the phone (D13, D33): the downloaded APK goes to the app's cache, and Android's installer
/// opens it, which asks the user to confirm. Android installs it only over the same signing key (the release key), and
/// only once the user lets Teddy install apps (its «install unknown apps» setting, asked for once).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's installer and settings: tried on the phone (docs/deployment.md); when to call them is UpdateBar's, tested in BudgetManager.Ui.Tests.")]
internal sealed class AndroidInstaller : IAppInstaller
{
    private const string ApkType = "application/vnd.android.package-archive";

    public string InstalledVersion => AppInfo.Current.VersionString;

    public bool MayInstall => Android.App.Application.Context.PackageManager!.CanRequestPackageInstalls();

    public void AskToInstall()
    {
        var context = Android.App.Application.Context;
        var settings = new Intent(Android.Provider.Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + context.PackageName));
        settings.AddFlags(ActivityFlags.NewTask);
        context.StartActivity(settings);
    }

    public async Task InstallAsync(Stream apk, CancellationToken cancellationToken)
    {
        // One file, written over each time: the cache is the app's own, and Android may clear it.
        var folder = Path.Combine(FileSystem.CacheDirectory, "updates");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "teddy-update.apk");
        await using (var target = File.Create(file))
        {
            await apk.CopyToAsync(target, cancellationToken);
        }

        // MAUI shares it with the installer through its own FileProvider, read-only, for that one request.
        await Launcher.Default.OpenAsync(new OpenFileRequest(AppInfo.Current.Name, new ReadOnlyFile(file, ApkType)));
    }
}
