using System.Security.Cryptography;
using System.Text;

namespace BudgetManager.Infrastructure.Auth;

/// <summary>
/// Hashes pairing codes with HMAC-SHA256 and a server-side key. Codes are short (40 bits), so a plain
/// hash could be reversed from a database copy in seconds; without the key it can't.
/// </summary>
public sealed class PairingCodeHasher
{
    /// <summary>The key must be at least 256 bits.</summary>
    public const int MinimumKeyBytes = 32;

    private readonly byte[] _key;

    public PairingCodeHasher(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < MinimumKeyBytes)
        {
            throw new ArgumentException($"The pairing code key must be at least {MinimumKeyBytes} bytes.", nameof(key));
        }

        _key = [.. key];
    }

    /// <summary>Hashes a code in canonical form (see <c>PairingCodes.Normalize</c>).</summary>
    public byte[] Hash(string canonicalCode)
    {
        ArgumentException.ThrowIfNullOrEmpty(canonicalCode);
        return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(canonicalCode));
    }
}
