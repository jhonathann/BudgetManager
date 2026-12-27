using System.Diagnostics.CodeAnalysis;
using System.Text;
using Android.Content;
using Android.Content.PM;
using AndroidX.Core.App;
using BudgetManager.Ui.Capture;

namespace BudgetManager.Mobile.Capture;

/// <summary>
/// Notification access on the phone (D7, #111): given by the user in the phone's settings, for
/// <see cref="BankNotificationListener"/>; and a bank's masked samples saved to the phone's Downloads (#111 part 2).
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's settings and media store: tried on the phone (docs/development.md); what the screen does with them is tested in BudgetManager.Ui.Tests.")]
internal sealed class AndroidCaptureDevice : ICaptureDevice
{
    private static int _reconnecting;

    private static Context Context => Android.App.Application.Context;

    private static ComponentName Listener => new(Context, Java.Lang.Class.FromType(typeof(BankNotificationListener)));

    public bool Available => true;

    public bool HasAccess => Given;

    private static bool Given => NotificationManagerCompat.GetEnabledListenerPackages(Context)?.Contains(Context.PackageName!) ?? false;

    /// <summary>
    /// Has Android connect the listener again when Teddy starts with access given and it is still disconnected a moment
    /// later: a stopped app (force-stopped, or killed by the phone, as Xiaomi does from Recents) stays disconnected, and
    /// would miss every notification. Asking for a rebind isn't enough there; turning the listener off and on, for
    /// Android a change of the app, is. One at a time (two quick starts don't toggle twice).
    /// </summary>
    public static void Reconnect()
    {
        if (!Given || Interlocked.Exchange(ref _reconnecting, 1) == 1)
        {
            return;
        }

        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            try
            {
                if (!BankNotificationListener.Connected)
                {
                    Context.PackageManager!.SetComponentEnabledSetting(Listener, ComponentEnabledState.Disabled, ComponentEnableOption.DontKillApp);
                    Context.PackageManager.SetComponentEnabledSetting(Listener, ComponentEnabledState.Default, ComponentEnableOption.DontKillApp);
                }
            }
            catch (Java.Lang.Exception)
            {
                // Not reconnected: the next start tries again (or the user turns access off and on).
            }
            finally
            {
                Interlocked.Exchange(ref _reconnecting, 0);
            }
        }, TaskScheduler.Default);
    }

    public void AskForAccess()
    {
        // Straight to Teddy's own switch where the phone has it; else the list of apps with notification access.
        var own = new Intent(Android.Provider.Settings.ActionNotificationListenerDetailSettings)
            .PutExtra(Android.Provider.Settings.ExtraNotificationListenerComponentName, Listener.FlattenToString())
            .AddFlags(ActivityFlags.NewTask);
        try
        {
            Context.StartActivity(own);
        }
        catch (ActivityNotFoundException)
        {
            Context.StartActivity(new Intent(Android.Provider.Settings.ActionNotificationListenerSettings).AddFlags(ActivityFlags.NewTask));
        }
    }

    /// <summary>
    /// Saves an app's masked samples to the phone's Downloads folder through the media store (no permission needed since
    /// Android 10), that app's earlier ones deleted first: the user copies the file to the PC from there. It shows only
    /// once written whole (pending until then); the name it got (the media store may change it), or null. A save and a
    /// delete never run at once; a sign-out before the save's turn is caught after it (CapturedNotifications.ExportAsync).
    /// </summary>
    public async Task<string?> SaveSamplesAsync(MaskedSamples samples)
    {
        await Files.WaitAsync();
        try
        {
            Forget($"{MaskedSamples.FilePrefix}{samples.Package}-%", olderThan: null);
            return await WriteAsync(samples);
        }
        finally
        {
            Files.Release();
        }
    }

    /// <summary>
    /// Deletes the samples Teddy saved to Downloads, all or those saved before <paramref name="olderThan"/> (only its
    /// own: the media store shows an app no other's), trashed or half-written ones too. False when it couldn't.
    /// </summary>
    public async Task<bool> ForgetSamplesAsync(DateTimeOffset? olderThan)
    {
        await Files.WaitAsync();
        try
        {
            return Forget($"{MaskedSamples.FilePrefix}%", olderThan);
        }
        finally
        {
            Files.Release();
        }
    }

    private static readonly SemaphoreSlim Files = new(1, 1);

    private static async Task<string?> WriteAsync(MaskedSamples samples)
    {
        var resolver = Context.ContentResolver!;
        Android.Net.Uri? saved = null;
        try
        {
            var values = new ContentValues();
            values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, samples.FileName);
            values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "application/octet-stream"); // its name kept as given (.jsonl)
            values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryDownloads);
            values.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 1);
            saved = resolver.Insert(Android.Provider.MediaStore.Downloads.ExternalContentUri, values);
            if (saved is null)
            {
                return null;
            }

            await using (var stream = resolver.OpenOutputStream(saved) ?? throw new IOException("No stream to write the file to."))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(samples.Content));
            }

            var done = new ContentValues();
            done.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 0);
            if (resolver.Update(saved, done, null, null) != 1)
            {
                throw new IOException("The file couldn't be made visible.");
            }

            return NameOf(resolver, saved) ?? samples.FileName;
        }
        catch (Exception exception) when (exception is IOException or Java.Lang.Exception)
        {
            if (saved is not null)
            {
                Delete(resolver, saved); // no half-written file left behind
            }

            return null;
        }
    }

    // Teddy's own exports named so (a LIKE pattern), saved before a time or all, pending and trashed ones included.
    private static bool Forget(string named, DateTimeOffset? olderThan)
    {
        try
        {
            var selection = $"{Android.Provider.MediaStore.IMediaColumns.DisplayName} LIKE ?";
            List<string> arguments = [named];
            if (olderThan is { } before)
            {
                selection += $" AND {Android.Provider.MediaStore.IMediaColumns.DateAdded} < ?";
                arguments.Add(before.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            var query = new Android.OS.Bundle();
            query.PutString(ContentResolver.QueryArgSqlSelection, selection);
            query.PutStringArray(ContentResolver.QueryArgSqlSelectionArgs, [.. arguments]);
            query.PutInt(Android.Provider.MediaStore.QueryArgMatchPending, (int)Android.Provider.MediaStoreMatchBehavior.Include);
            query.PutInt(Android.Provider.MediaStore.QueryArgMatchTrashed, (int)Android.Provider.MediaStoreMatchBehavior.Include);
            Context.ContentResolver!.Delete(Android.Provider.MediaStore.Downloads.ExternalContentUri, query);
            return true;
        }
        catch (Java.Lang.Exception)
        {
            return false; // left: the next export, sign-in or sign-out tries again
        }
    }

    private static string? NameOf(ContentResolver resolver, Android.Net.Uri file)
    {
        using var row = resolver.Query(file, [Android.Provider.MediaStore.IMediaColumns.DisplayName], null, null, null);
        return row is not null && row.MoveToFirst() ? row.GetString(0) : null;
    }

    private static void Delete(ContentResolver resolver, Android.Net.Uri file)
    {
        try
        {
            resolver.Delete(file, null, null);
        }
        catch (Java.Lang.Exception)
        {
            // Pending, it isn't shown, and Android removes it in a few days.
        }
    }
}
