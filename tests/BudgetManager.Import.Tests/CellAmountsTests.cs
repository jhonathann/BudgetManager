using System.Globalization;
using BudgetManager.Import.Workbooks;

namespace BudgetManager.Import.Tests;

/// <summary>How a cell's amounts are read (#27). Amounts are made up (D12).</summary>
public class CellAmountsTests
{
    [Theory]
    [InlineData("700000+120000", "820000", "700000|120000")]
    [InlineData(" 100 + 50 - 20 ", "130", "100|50|-20")]
    [InlineData("100 +\n50", "150", "100|50")] // a line break between the sign and the number
    [InlineData("-5000", "-5000", "-5000")]
    [InlineData("1500.5+0", "1500.5", "1500.5")]
    public void A_formula_that_only_adds_numbers_gives_one_amount_per_term(string formula, string result, string amounts)
    {
        var read = CellAmounts.Of(new Cell(formula, result, CellKind.Number));

        Assert.Equal(amounts.Split('|').Select(a => decimal.Parse(a, CultureInfo.InvariantCulture)), read.Values);
        Assert.False(read.KeptWhole);
        Assert.False(read.Unreadable);
    }

    [Theory]
    [InlineData("3*15000", "45000")]
    [InlineData("١٢+٣", "15")] // digits that aren't 0-9: not a plain sum
    [InlineData("123456789012345678901+1", "123456789012345678902")] // a term too long to be an amount: not split
    public void Any_other_formula_keeps_its_result_as_one_amount(string formula, string result)
    {
        var read = CellAmounts.Of(new Cell(formula, result, CellKind.Number));

        Assert.Equal([decimal.Parse(result, CultureInfo.InvariantCulture)], read.Values);
        Assert.True(read.KeptWhole);
    }

    [Theory]
    [InlineData(null, null, CellKind.Number)]
    [InlineData(null, " ", CellKind.Number)]
    [InlineData(null, "0", CellKind.Number)]
    [InlineData(null, " ", CellKind.Text)]
    [InlineData("E2*0", "0", CellKind.Number)]
    [InlineData("E2*E3", null, CellKind.Number)] // a formula whose result wasn't saved
    public void Empty_blank_and_zero_cells_have_no_amount(string? formula, string? value, CellKind kind)
    {
        var read = CellAmounts.Of(new Cell(formula, value, kind));

        Assert.Empty(read.Values);
        Assert.False(read.Unreadable);
    }

    [Theory]
    [InlineData(null, "Nota", CellKind.Text)]
    [InlineData(null, "#N/A", CellKind.NotANumber)]
    [InlineData(null, "1", CellKind.NotANumber)] // TRUE
    [InlineData(null, "abc", CellKind.Number)]
    [InlineData("A1/0", "#DIV/0!", CellKind.NotANumber)]
    public void A_value_that_isnt_a_number_is_unreadable(string? formula, string? value, CellKind kind)
    {
        Assert.True(CellAmounts.Of(new Cell(formula, value, kind)).Unreadable);
        Assert.Null(CellAmounts.Value(new Cell(formula, value, kind)));
    }

    [Fact]
    public void A_missing_cell_has_no_amount() => Assert.Empty(CellAmounts.Of(null).Values);

    [Fact]
    public void A_typed_number_is_one_amount_even_in_exponent_form()
    {
        Assert.Equal([1234.567891m], CellAmounts.Of(new Cell(null, "1234.567891", CellKind.Number)).Values);
        Assert.Equal([0.35m], CellAmounts.Of(new Cell(null, "3.5E-1", CellKind.Number)).Values);
        Assert.Equal(0m, CellAmounts.Value(null));
        Assert.Equal(3_000_000m, CellAmounts.Value(new Cell("2500000+E2", "3000000", CellKind.Number)));
    }

    [Fact]
    public void Column_letters_go_past_z()
    {
        Assert.Equal(("AB", 12), ColumnLetters.Split("AB12"));
        Assert.Equal(28, ColumnLetters.Number("AB"));
        Assert.Throws<InvalidDataException>(() => ColumnLetters.Split(null));
    }
}
