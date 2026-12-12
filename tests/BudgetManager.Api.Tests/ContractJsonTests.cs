using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;

namespace BudgetManager.Api.Tests;

/// <summary>The wire format (D25): what the API and the apps send and accept.</summary>
public class ContractJsonTests
{
    public static TheoryData<Enum> EveryDomainEnumValue
    {
        get
        {
            var data = new TheoryData<Enum>();
            foreach (var type in typeof(Member).Assembly.GetExportedTypes().Where(t => t.IsEnum))
            {
                foreach (Enum value in Enum.GetValues(type))
                {
                    data.Add(value);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryDomainEnumValue))]
    public void Every_enum_value_has_the_same_name_on_the_wire_as_in_the_database(Enum value)
    {
        var json = JsonSerializer.Serialize(value, value.GetType(), ContractJson.Options);

        Assert.Equal($"\"{EnumColumns.ToSnakeCase(value.ToString())}\"", json);
        Assert.Equal(value, JsonSerializer.Deserialize(json, value.GetType(), ContractJson.Options));
    }

    [Fact]
    public void Names_with_several_words_are_snake_case() =>
        Assert.Equal("\"token_reuse\"", JsonSerializer.Serialize(RevocationReason.TokenReuse, ContractJson.Options));

    [Theory]
    [InlineData("\"web\"", DevicePlatform.Web)]
    [InlineData("\"WEB\"", DevicePlatform.Web)] // names match without regard to case
    [InlineData("null", null)]
    public void Enum_names_are_read(string platform, DevicePlatform? expected) =>
        Assert.Equal(expected, Read(platform).Platform);

    [Theory]
    [InlineData("\"ios\"")]
    [InlineData("\"\"")]
    [InlineData("1")] // enums never travel as numbers
    [InlineData("\"1\"")]
    [InlineData("\"android, web\"")] // not a flags enum: no combinations
    [InlineData("\"android\\u002c web\"")] // not even with the comma escaped
    public void Anything_else_is_refused(string platform) =>
        Assert.Throws<JsonException>(() => Read(platform));

    [Fact]
    public void The_shared_options_are_read_only() =>
        Assert.Throws<InvalidOperationException>(() => ContractJson.Configure(ContractJson.Options));

    [Fact]
    public void Configuring_needs_options() =>
        Assert.Throws<ArgumentNullException>(() => ContractJson.Configure(null!));

    private static RedeemPairingCodeRequest Read(string platform) =>
        JsonSerializer.Deserialize<RedeemPairingCodeRequest>($$"""{"platform":{{platform}}}""", ContractJson.Options)!;
}
