using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace BudgetManager.Domain.Members;

/// <summary>
/// Device tokens (D15): 256 random bits, given to a device once when it pairs. Only the SHA-256 hash is
/// stored; with this much randomness a plain hash is enough (no salt or key needed).
/// </summary>
public static class DeviceTokens
{
    public const int ByteLength = 32;

    /// <summary>32 bytes in URL-safe base64 without padding.</summary>
    public const int EncodedLength = 43;

    /// <summary>A new token, URL-safe base64 without padding (43 characters).</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ByteLength));

    /// <summary>
    /// True if the value has the shape of a token this app issues: 43 characters of URL-safe base64.
    /// Lets callers reject garbage before doing any work with it.
    /// </summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: EncodedLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static byte[] Hash(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        return SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }
}
