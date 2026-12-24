using System.Diagnostics.CodeAnalysis;
using Android.Content;
using Android.Content.PM;
using BudgetManager.Ui.Updates;
using FileProvider = AndroidX.Core.Content.FileProvider;

namespace BudgetManager.Mobile.Updates;

/// <summary>
/// Installs Teddy's updates on the phone (D13, D33). The downloaded APK goes to the app's cache; before Android's
/// installer opens it, it must be this app (same id), signed with the installed one's key (or a key it rotated to from
/// it), and newer:
/// Android's own same-key rule covers only an APK with this app's id, so a lookalike under another id would otherwise
/// install as a new app. The installer asks the user to confirm, and opens only once the user lets Teddy install apps
/// (its «install unknown apps» setting, asked for once).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's package manager, installer and settings: tried on the phone (docs/deployment.md); when to call them is UpdateBar's, tested in BudgetManager.Ui.Tests.")]
internal sealed class AndroidInstaller : IAppInstaller
{
    private const string ApkType = "application/vnd.android.package-archive";

    private static Context Context => Android.App.Application.Context;

    // One file, written over each time: the cache is the app's own, and Android may clear it. The FileProvider
    // (the manifest, Resources/xml/update_files.xml) shares this folder only, read-only, with the installer.
    private static string Folder => Path.Combine(FileSystem.CacheDirectory, "updates");

    private static string FilePath => Path.Combine(Folder, "teddy-update.apk");

    public string InstalledVersion => AppInfo.Current.VersionString;

    public bool MayInstall => Context.PackageManager!.CanRequestPackageInstalls();

    public void AskToInstall()
    {
        var settings = new Intent(Android.Provider.Settings.ActionManageUnknownAppSources, Android.Net.Uri.Parse("package:" + Context.PackageName));
        settings.AddFlags(ActivityFlags.NewTask);
        Context.StartActivity(settings);
    }

    public Stream CreateDownload()
    {
        Directory.CreateDirectory(Folder);
        return File.Create(FilePath);
    }

    public Task InstallAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            if (!IsNewerTeddy())
            {
                File.Delete(FilePath);
                throw new InvalidDataException("The download isn't a newer Teddy signed with the installed one's key.");
            }

            var apk = FileProvider.GetUriForFile(Context, Context.PackageName + ".updates", new Java.IO.File(FilePath))!;
            var install = new Intent(Intent.ActionView);
            install.SetDataAndType(apk, ApkType);
            install.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            Context.StartActivity(install);
        }
        catch (Java.Lang.Exception e)
        {
            throw new IOException("Android couldn't open the update.", e);
        }
    }, cancellationToken);

    private static bool IsNewerTeddy()
    {
        var packages = Context.PackageManager!;
        var flags = PackageManager.PackageInfoFlags.Of((long)PackageInfoFlags.SigningCertificates);
        var download = packages.GetPackageArchiveInfo(FilePath, flags);
        var installed = packages.GetPackageInfo(Context.PackageName!, flags);
        var installedSigners = Signers(installed);
        return download is not null
            && download.PackageName == installed.PackageName
            && download.LongVersionCode > installed.LongVersionCode
            && Signers(download).Count > 0
            && installedSigners.Count > 0
            && installedSigners.IsSubsetOf(Lineage(download));
    }

    // The certificates the APK is signed with now, as text to compare (none when Android couldn't read them).
    private static HashSet<string> Signers(PackageInfo? package) =>
        [.. (package?.SigningInfo?.GetApkContentsSigners() ?? []).Select(s => s.ToCharsString()).OfType<string>()];

    // Those, and the keys it proves it rotated from (as Android itself accepts: a new key signed by the old one).
    private static HashSet<string> Lineage(PackageInfo package) =>
        [.. Signers(package), .. (package.SigningInfo?.GetSigningCertificateHistory() ?? []).Select(s => s.ToCharsString()).OfType<string>()];
}
