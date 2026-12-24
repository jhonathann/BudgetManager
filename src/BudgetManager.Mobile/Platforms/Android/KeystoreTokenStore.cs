using System.Diagnostics.CodeAnalysis;
using System.Text;
using Android.Security.Keystore;
using Android.Systems;
using BudgetManager.Ui.Auth;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace BudgetManager.Mobile;

/// <summary>
/// The device token on the phone (D15, #108): in the app's private files, encrypted (AES-GCM) with a key the Android
/// Keystore keeps and never lets out, so the file alone is no use. Kept out of Android's backups and device transfers
/// (the manifest), so a copy of it never reaches another phone. <see cref="SetAsync"/> is durable when it returns, as
/// <see cref="IDeviceTokenStore"/> requires: the new file is written and flushed to disk, then renamed over the old one
/// (one or the other, never half) and the folder flushed too. A failure throws; AppTransport says what each means.
/// One for the device (registered once), and AppTransport calls it one at a time.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's Keystore and file system: tried on the phone (docs/development.md); the rules for its failures are AppTransport's, tested in BudgetManager.Ui.Tests.")]
internal sealed class KeystoreTokenStore : IDeviceTokenStore
{
    private const string KeyAlias = "device-token";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int IvLength = 12;
    private const int TagBits = 128;

    private static string Folder => FileSystem.AppDataDirectory;

    private static string FilePath => Path.Combine(Folder, "device-token");

    public Task<string?> GetAsync()
    {
        if (!File.Exists(FilePath))
        {
            return Task.FromResult<string?>(null);
        }

        var stored = File.ReadAllBytes(FilePath);
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(TagBits, stored, 0, IvLength));
        var token = cipher.DoFinal(stored, IvLength, stored.Length - IvLength)!;
        return Task.FromResult<string?>(Encoding.UTF8.GetString(token));
    }

    public Task SetAsync(string deviceToken)
    {
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key());
        var iv = cipher.GetIV()!;
        var encrypted = cipher.DoFinal(Encoding.UTF8.GetBytes(deviceToken))!;

        var next = FilePath + ".next";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(iv);
            file.Write(encrypted);
            file.Flush(flushToDisk: true);
        }

        File.Move(next, FilePath, overwrite: true);
        FlushFolder();
        return Task.CompletedTask;
    }

    public Task RemoveAsync()
    {
        File.Delete(FilePath);
        FlushFolder();
        return Task.CompletedTask;
    }

    // A rename is only on disk once the folder's own entry is: flush it as the file was.
    private static void FlushFolder()
    {
        var folder = Os.Open(Folder, OsConstants.ORdonly, 0)!;
        try
        {
            Os.Fsync(folder);
        }
        finally
        {
            Os.Close(folder);
        }
    }

    // The app's key, made the first time: AES-256 for GCM, held by the Keystore (hardware-backed where the phone has it).
    private static IKey Key()
    {
        var store = KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        if (store.GetKey(KeyAlias, null) is { } key)
        {
            return key;
        }

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        generator.Init(new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return generator.GenerateKey()!;
    }
}
