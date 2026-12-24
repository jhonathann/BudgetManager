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
/// <item>Two keys take turns, and the file starts with the one that sealed it. A key the Keystore refuses when saving
/// (for good, or a passing fault) is left for the other, made anew, and deleted only once the new file is in place: a
/// failure on the way keeps the old file and its key, so the token it holds still signs in. Reading never makes a key:
/// with none, the file is unreadable.</item>
/// <item>The work runs off the screen's thread. A failure throws; AppTransport says what each means.</item>
/// </list>
/// One for the device (registered once), and AppTransport calls it one at a time.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Android's Keystore and file system: tried on the phone (docs/development.md); the rules for its failures are AppTransport's, tested in BudgetManager.Ui.Tests.")]
internal sealed class KeystoreTokenStore : IDeviceTokenStore
{
    private const string KeyAlias = "device-token-"; // and the slot: device-token-a, device-token-b
    private const int HeaderLength = 1; // the slot, 'a' or 'b'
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

        var stored = File.ReadAllBytes(FilePath);
        if (stored.Length <= HeaderLength + IvLength || stored[0] is not ((byte)'a' or (byte)'b'))
        {
            throw new InvalidOperationException("The device token's file isn't one this app wrote.");
        }

        var key = ExistingKey((char)stored[0])
            ?? throw new InvalidOperationException("The device token's key is gone.");
        using var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(TagBits, stored, HeaderLength, IvLength));
        var token = cipher.DoFinal(stored, HeaderLength + IvLength, stored.Length - HeaderLength - IvLength)!;
        return (string?)Encoding.UTF8.GetString(token);
    });

    public Task SetAsync(string deviceToken) => Task.Run(() =>
    {
        var slot = CurrentSlot();
        char? retired = null;
        byte[] sealedToken;
        try
        {
            sealedToken = Seal(deviceToken, ExistingKey(slot) ?? NewKey(slot));
        }
        catch (Exception e) when (e is KeyPermanentlyInvalidatedException or UnrecoverableKeyException or InvalidKeyException)
        {
            // Refused: the other slot's key, made anew. The refused one goes only once the new file is in place, so
            // until then the old file (and the token in it, still current) can be read with it.
            retired = slot;
            slot = slot == 'a' ? 'b' : 'a';
            sealedToken = Seal(deviceToken, NewKey(slot));
        }

        var next = FilePath + ".next";
        using (var file = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.WriteByte((byte)slot);
            file.Write(sealedToken);
            file.Flush(flushToDisk: true);
        }

        File.Move(next, FilePath, overwrite: true);
        FlushFolder();
        if (retired is { } old)
        {
            try
            {
                DeleteKey(old);
            }
            catch (KeyStoreException)
            {
                // The token is saved: a refused key left behind is harmless (that slot's next key replaces it).
            }
        }
    });

    public Task RemoveAsync() => Task.Run(() =>
    {
        File.Delete(FilePath);
        FlushFolder();
    });

    // The slot the file was sealed with: 'a' when there's no file, or it isn't one this app wrote (pairing writes over
    // it).
    private static char CurrentSlot()
    {
        if (!File.Exists(FilePath))
        {
            return 'a';
        }

        using var file = File.OpenRead(FilePath);
        return file.ReadByte() == 'b' ? 'b' : 'a';
    }

    // The IV, then the token encrypted with it (the file adds the slot in front).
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

    private static IKey? ExistingKey(char slot) => Keystore().GetKey(KeyAlias + slot, null);

    private static void DeleteKey(char slot) => Keystore().DeleteEntry(KeyAlias + slot);

    // AES-256 for GCM, held by the Keystore (hardware-backed where the phone has it). Replaces the slot's old key, if
    // any.
    private static IKey NewKey(char slot)
    {
        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
        generator.Init(new KeyGenParameterSpec.Builder(KeyAlias + slot, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(256)
            .Build());
        return generator.GenerateKey()!;
    }
}
