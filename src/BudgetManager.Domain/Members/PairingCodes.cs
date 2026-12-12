using System.Security.Cryptography;
using System.Text;

namespace BudgetManager.Domain.Members;

/// <summary>
/// One-time pairing codes (D15): 8 random characters shown as <c>K7QM-2XPF</c>, valid for 10 minutes.
/// The alphabet (Crockford base32) has no I, L, O or U, so codes are easy to read aloud and type.
/// </summary>
public static class PairingCodes
{
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>8 characters of 5 bits each: 40 bits, about 10^12 possible codes.</summary>
    public const int Length = 8;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>A new random code in canonical form (no hyphen), e.g. <c>K7QM2XPF</c>.</summary>
    public static string Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }

    /// <summary>The form shown to people: <c>K7QM2XPF</c> becomes <c>K7QM-2XPF</c>.</summary>
    public static string Format(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length != Length)
        {
            throw new ArgumentException($"A pairing code has {Length} characters.", nameof(code));
        }

        return $"{code[..4]}-{code[4..]}";
    }

    /// <summary>
    /// Turns what a person typed into the canonical code: any case, with or without the hyphen or spaces,
    /// and the usual look-alikes forgiven (O → 0, I and L → 1). Returns null if it can't be a valid code.
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        var builder = new StringBuilder(Length);
        foreach (var typed in input)
        {
            if (typed is '-' or ' ')
            {
                continue;
            }

            var c = char.ToUpperInvariant(typed) switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var other => other,
            };

            if (!Alphabet.Contains(c, StringComparison.Ordinal))
            {
                return null;
            }

            builder.Append(c);
        }

        return builder.Length == Length ? builder.ToString() : null;
    }
}
