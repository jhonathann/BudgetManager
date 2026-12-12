using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using BudgetManager.Domain.Members;

namespace BudgetManager.Domain.Tests.Members;

public class DeviceTokensTests
{
    [Fact]
    public void Tokens_carry_256_random_bits_in_url_safe_base64()
    {
        var token = DeviceTokens.Generate();

        Assert.Equal(43, token.Length);
        Assert.Equal(32, Base64Url.DecodeFromChars(token).Length);
        Assert.DoesNotContain(token, c => c is '+' or '/' or '=');
    }

    [Fact]
    public void Every_token_is_different()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => DeviceTokens.Generate()).ToHashSet();

        Assert.Equal(1000, tokens.Count);
    }

    [Fact]
    public void The_hash_is_the_sha256_of_the_token()
    {
        const string token = "made-up-token";

        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(token)), DeviceTokens.Hash(token));
    }

    [Fact]
    public void Generated_tokens_are_well_formed()
    {
        for (var i = 0; i < 100; i++)
        {
            Assert.True(DeviceTokens.IsWellFormed(DeviceTokens.Generate()));
        }
    }

    [Theory]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_01234")] // 43 URL-safe characters
    [InlineData("0123456789012345678901234567890123456789012")]
    public void Tokens_of_43_url_safe_characters_are_well_formed(string token) =>
        Assert.True(DeviceTokens.IsWellFormed(token));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_0123")]   // 42 characters
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_012345")] // 44 characters
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ+/01234")]  // standard base64, not URL-safe
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_0123=")]  // padding
    [InlineData("abcdefghijklmnopqrstuvwxyzABCDEFGHIJ-_0123é")]  // non-ASCII letter
    public void Anything_else_is_not_well_formed(string? token) =>
        Assert.False(DeviceTokens.IsWellFormed(token));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Hashing_requires_a_token(string? token) =>
        Assert.ThrowsAny<ArgumentException>(() => DeviceTokens.Hash(token!));
}
