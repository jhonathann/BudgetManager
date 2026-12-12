using System.Security.Cryptography;
using System.Text;
using BudgetManager.Infrastructure.Auth;

namespace BudgetManager.Infrastructure.Tests.Auth;

public class PairingCodeHasherTests
{
    private static readonly byte[] Key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];

    [Fact]
    public void The_hash_is_an_hmac_of_the_code_with_the_key()
    {
        var hasher = new PairingCodeHasher(Key);

        Assert.Equal(HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes("K7QM2XPF")), hasher.Hash("K7QM2XPF"));
        Assert.NotEqual(SHA256.HashData(Encoding.UTF8.GetBytes("K7QM2XPF")), hasher.Hash("K7QM2XPF"));
    }

    [Fact]
    public void A_different_key_gives_a_different_hash()
    {
        var other = new PairingCodeHasher([.. Key.Select(b => (byte)(b + 1))]);

        Assert.NotEqual(new PairingCodeHasher(Key).Hash("K7QM2XPF"), other.Hash("K7QM2XPF"));
    }

    [Fact]
    public void The_key_is_copied_so_later_changes_to_the_array_do_not_matter()
    {
        var key = Key.ToArray();
        var hasher = new PairingCodeHasher(key);
        var before = hasher.Hash("K7QM2XPF");

        key[0] ^= 0xFF;

        Assert.Equal(before, hasher.Hash("K7QM2XPF"));
    }

    [Fact]
    public void A_32_byte_key_is_the_minimum()
    {
        Assert.Throws<ArgumentException>(() => new PairingCodeHasher(new byte[31]));
        _ = new PairingCodeHasher(new byte[32]);
    }

    [Fact]
    public void A_key_is_required() =>
        Assert.Throws<ArgumentNullException>(() => new PairingCodeHasher(null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_code_is_required(string? code) =>
        Assert.ThrowsAny<ArgumentException>(() => new PairingCodeHasher(Key).Hash(code!));
}
