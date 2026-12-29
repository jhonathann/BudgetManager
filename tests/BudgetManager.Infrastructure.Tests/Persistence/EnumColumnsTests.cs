using BudgetManager.Domain.Accounts;
using BudgetManager.Infrastructure.Persistence;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class EnumColumnsTests
{
    [Theory]
    [InlineData("Bank", "bank")]
    [InlineData("CreditCard", "credit_card")]
    [InlineData("A", "a")]
    public void Converts_pascal_case_to_snake_case(string pascal, string snake) =>
        Assert.Equal(snake, EnumColumns.ToSnakeCase(pascal));

    [Fact]
    public void Every_enum_value_round_trips()
    {
        foreach (var kind in Enum.GetValues<AccountKind>())
        {
            Assert.Equal(kind, EnumColumns.Parse<AccountKind>(EnumColumns.ToSnakeCase(kind.ToString())));
        }
    }

    [Fact]
    public void An_unknown_value_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => EnumColumns.Parse<AccountKind>("brokerage"));

    [Fact]
    public void An_empty_name_is_rejected() =>
        Assert.Throws<ArgumentException>(() => EnumColumns.ToSnakeCase(""));
}
