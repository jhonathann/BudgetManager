using System.Diagnostics.CodeAnalysis;
using System.Text;
using Android.Security.Keystore;
using Android.Systems;
using BudgetManager.Ui.Auth;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace BudgetManager.Mobile.Auth;

/// <summary>
/// The device token on the phone (D15, D32): in the app's private files, encrypted (AES-GCM) with a key the Android
/// Keystore keeps and never lets out, so the file alone is no use. Kept out of Android's backups and device transfers
/// (the manifest), so a copy of it never reaches another phone. Not MAUI's SecureStorage: it saves in the background
/// (Android's SharedPreferences apply), and <see cref="IDeviceTokenStore"/> needs a save on disk when it returns.
/// <list type="bullet">
/// <item><see cref="SetAsync"/> writes the new file and flushes it to disk, renames it over the old one (one or the
/// other, never half) and flushes the folder too.</item>
/// <item>A key the Keystore refuses for good (an Android or vendor fault) is replaced when saving: the new token is
/// written with a new key (the old file couldn't be read anyway). Reading never makes a key: with none, the file is
/// unreadable.</item>
/// <item>The work runs off the screen's thread. A failure throws; AppTransport says what each means.</item>
/// </list>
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

    public Task<string?> GetAsync() => Task.Run(() =>
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        var key = ExistingKey() ?? throw new InvalidOperationException("The device token's key is gone.");
        var stored = File.ReadAllBytes(FilePath);
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(TagBits, stored, 0, IvLength));
        var token = cipher.DoFinal(stored, IvLength, stored.Length - IvLength)!;
        return (string?)Encoding.UTF8.GetString(token);
    });

    public Task SetAsync(string deviceToken) => Task.Run(() =>
    {
        byte[] sealedToken;
        try
        {
            sealedToken = Seal(deviceToken, ExistingKey() ?? NewKey());
        }
        catch (Exception e) when (e is KeyPermanentlyInvalidatedException or UnrecoverableKeyException or InvalidKeyException)
        {
            DeleteKey(); // refused for good: a new one (the file it locked couldn't be read either)
            sealedToken = Seal(deviceToken, NewKey());
        }

        var next = FilePath + ".next";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(sealedToken);
            file.Flush(flushToDisk: true);
        }

        File.Move(next, FilePath, overwrite: true);
        FlushFolder();
    });

    public Task RemoveAsync() => Task.Run(() =>
    {
        File.Delete(FilePath);
        FlushFolder();
    });

    // The IV, then the token encrypted with it.
    private static byte[] Seal(string deviceToken, IKey key)
    {
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, key);
        return [.. cipher.GetIV()!, .. cipher.DoFinal(Encoding.UTF8.GetBytes(deviceToken))!];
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

    private static KeyStore Keystore()
    {
        var store = KeyStore.GetInstance("AndroidKeyStore")!;
        store.Load(null);
        return store;
    }

    private static IKey? ExistingKey() => Keystore().GetKey(KeyAlias, null);

    private static void DeleteKey() => Keystore().DeleteEntry(KeyAlias);

    // AES-256 for GCM, held by the Keystore (hardware-backed where the phone has it).
    private static IKey NewKey()
    {
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        generator.Init(new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return generator.GenerateKey()!;
    }
}
