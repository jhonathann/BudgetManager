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

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Hashing_requires_a_token(string? token) =>
        Assert.ThrowsAny<ArgumentException>(() => DeviceTokens.Hash(token!));
}
