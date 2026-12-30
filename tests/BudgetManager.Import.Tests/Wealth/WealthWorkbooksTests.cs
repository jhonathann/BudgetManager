using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Wealth;
using BudgetManager.Import.Wealth;
using BudgetManager.Import.Workbooks;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Import.Tests.Wealth;

/// <summary>Reading the wealth history (#182, D35). Everything is made up (D12).</summary>
public class WealthWorkbooksTests
{
    /// <summary>The evening of the last day the workbooks have, in Bogotá: already the next day in UTC.</summary>
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 2, 2, 3, 0, 0, TimeSpan.Zero));

    private readonly TestWorkbook _investments = FamilyWealth.Investments();
    private readonly TestWorkbook _budget = FamilyWealth.Budget();
    private AccountMap _map = FamilyWealth.Map();

    // ---- What is read

    [Fact]
    public void The_accounts_and_their_records_are_read()
    {
        var accounts = Read().Request!.Accounts!;

        Assert.Equal(
            [("Fondo A", AccountKind.Investment, "Banco Uno", "Ana", true), ("Cuenta", AccountKind.Bank, null, null, false), ("Casa", AccountKind.Asset, null, null, false)],
            accounts.Select(a => (a.Name!, a.Kind!.Value, a.Institution, a.Owner, a.FollowsReturn!.Value)));
        Assert.Equal([Record(2025, 1, 1, 0m, 1_000_000m), Record(2025, 7, 1, 1_050_000m, 200_000m), Record(2026, 1, 1, 1_300_000m, 0m)], accounts[0].Records);
        Assert.Equal([Record(2026, 1, 1, 500_000m, 0m), Record(2026, 2, 1, 0m, 0m)], accounts[1].Records); // a 0 is a value, an empty cell isn't
        Assert.Equal([Record(2025, 1, 1, 300_000_000m, 0m), Record(2026, 1, 1, 300_000_000m, 0m), Record(2026, 2, 1, 300_000_000m, 0m)], accounts[2].Records);
    }

    [Fact]
    public void An_account_without_a_name_takes_its_tabs_or_rows()
    {
        _map = _map with { Rows = [_map.Rows![0] with { Name = null }] };

        Assert.Equal(["Fondo A", "CUENTA A"], Read().Request!.Accounts!.Select(a => a.Name));
    }

    [Fact]
    public void A_first_value_above_what_was_put_in_is_the_value_before_it()
    {
        Fund()[("C", 22)] = 1_010_000m;

        Assert.Equal(Record(2025, 1, 1, 10_000m, 1_000_000m), Read().Request!.Accounts![0].Records![0]);
    }

    [Fact]
    public void Values_beyond_the_cent_are_rounded_half_up_and_the_value_after_is_the_sheets()
    {
        FamilyWealth.Row(Fund(), 24, new DateOnly(2025, 7, 1), 200_000.125m, 1_250_000.555m);
        _budget.Tab("BALANCE PERSONAL ")[("B", 4)] = 0.125m;

        var result = Read();

        Assert.Equal(Record(2025, 7, 1, 1_050_000.43m, 200_000.13m), result.Request!.Accounts![0].Records![1]);
        Assert.Equal(0.13m, result.Request.Accounts[1].Records![0].ValueBefore);
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "Fondo A" && f.What == "1 records rounded to the cent.");
        Assert.Contains(result.Findings, f => !f.IsError && f.Where == "BALANCE PERSONAL!B4" && f.What == "Rounded to the cent: 0.13.");
    }

    [Fact]
    public void Days_with_several_rows_are_noted()
    {
        Assert.Contains(Read().Findings, f => !f.IsError && f.Where == "Fondo A" && f.What.StartsWith("1 days with several rows", StringComparison.Ordinal));

        Fund().Remove(("A", 24));
        Fund().Remove(("B", 24));
        Fund().Remove(("C", 24));

        Assert.DoesNotContain(Read().Findings, f => f.Where == "Fondo A");
    }

    [Fact]
    public void What_isnt_in_the_accounts_file_is_noted_and_left_out()
    {
        FamilyWealth.AccountTab(_investments, "Fondo B");

        var result = Read();

        Assert.Equal(3, result.Request!.Accounts!.Count);
        Assert.Equal(
            [("Fondo B", "An account's tab that isn't in the accounts file: left out."), ("BALANCE PERSONAL!A5", "\"FONDOS\" isn't in the accounts file: left out.")],
            result.Findings.Where(f => f.What.EndsWith("left out.", StringComparison.Ordinal)).Select(f => (f.Where, f.What)));
    }

    [Fact]
    public void A_tab_without_the_table_and_a_row_without_a_label_are_noted_too()
    {
        _investments.Tab("Fondo C")[("A", 21)] = "Fecha"; // its header changed: not taken for an account's
        _budget.Tab("BALANCE PERSONAL ")[("C", 7)] = 5_000m;

        var notes = Read().Findings.Where(f => !f.IsError).Select(f => (f.Where, f.What)).ToList();

        Assert.Contains(("Fondo C", "A tab without an account's table that isn't in the accounts file: left out."), notes);
        Assert.Contains(("BALANCE PERSONAL!A7", "A row with values and no label: left out."), notes);
        Assert.DoesNotContain(notes, n => n.Where == "Summary");
    }

    // ---- The check

    [Fact]
    public void Each_followed_accounts_figures_are_checked_against_its_tab()
    {
        var result = Read();

        var line = Assert.Single(result.Check.Followed);
        Assert.Equal((1_200_000m, 1_300_000m), (line.App.PutIn, line.App.Value));
        Assert.True(line.Matches, $"{line.App.Xirr}");
        Assert.Equal((line.App.Xirr, 0.12m), (result.Check.Together.Xirr, result.Check.SheetTogether));
    }

    [Fact]
    public void All_together_their_flows_are_pooled()
    {
        FamilyWealth.AccountTab(_investments, "Fondo B")[("C", 25)] = 2_000_000m;
        _map = _map with { Tabs = [_map.Tabs![0], _map.Tabs[0] with { Tab = "Fondo B" }] };

        var check = Read().Check;

        Assert.Equal((2_400_000m, 3_300_000m), (check.Together.PutIn, check.Together.Value));
        Assert.True(check.Together.Xirr > check.Followed[0].App.Xirr && check.Together.Xirr < check.Followed[1].App.Xirr);
    }

    [Theory]
    [InlineData(1, 0, 0, true)]
    [InlineData(1.01, 0, 0, false)]
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 1.01, 0, false)]
    [InlineData(0, 0, 0.0001, true)]
    [InlineData(0, 0, -0.0001, true)]
    [InlineData(0, 0, 0.0002, false)]
    public void Up_to_a_peso_and_a_hundredth_of_a_point_apart_is_the_same(double putIn, double value, double xirr, bool same) =>
        Assert.Equal(same, new FollowedCheck("Fondo", new ReturnFigures(100m, 110m, 10m, 0.1m, 0.1m),
            new SheetFigures(100m + (decimal)putIn, 110m + (decimal)value, 0.1m + (decimal)xirr)).Matches);

    [Theory]
    [InlineData("C", 3)]
    [InlineData("C", 4)]
    [InlineData("I", 3)]
    public void A_figure_that_differs_or_isnt_a_number_doesnt_match(string column, int row)
    {
        Fund()[(column, row)] = 2m;
        Assert.False(Assert.Single(Read().Check.Followed).Matches);

        foreach (var none in new object[] { new TestWorkbook.NotANumber("#N/A"), new TestWorkbook.Unsaved("A1*2"), new TestWorkbook.Blank() })
        {
            Fund()[(column, row)] = none;
            var check = Assert.Single(Read().Check.Followed);
            Assert.False(check.Matches);
            Assert.Null((column, row) switch { ("C", 3) => check.Sheet.PutIn, ("C", 4) => check.Sheet.Value, _ => check.Sheet.Xirr });
        }
    }

    [Fact]
    public void A_summary_that_isnt_there_or_has_no_figure_or_total_gives_no_rate()
    {
        _investments.Tab("Summary")[("F", 5)] = new TestWorkbook.Unsaved("A1*2");
        Assert.Null(Read().Check.SheetTogether);

        _investments.Tab("Summary").Remove(("A", 5));
        Assert.Null(Read().Check.SheetTogether);

        _investments.Remove("Summary");
        Assert.Null(Read().Check.SheetTogether);
    }

    // ---- What can't be read

    [Theory]
    [InlineData("A", "ayer", "Not a date.")]
    [InlineData("A", 0, "Not a date.")]
    [InlineData("A", 3_000_000, "Not a date.")]
    [InlineData("A", 1_000, "to today")]     // 1902
    [InlineData("A", 400_000, "to today")]   // 2995
    [InlineData("B", "nada", "Not a number")]
    [InlineData("C", "nada", "Not a number")]
    [InlineData("C", null, "A row with no value.")]
    [InlineData("C", -5, "0 or more")]
    [InlineData("C", 9_000_000_000_000, "12 digits")]
    [InlineData("B", 7e28, "12 digits")] // adding it up would overflow
    public void A_cell_the_apps_rules_refuse_is_an_error_where_it_is(string column, object? value, string message)
    {
        Fund()[(column, 25)] = value ?? new TestWorkbook.Blank();

        AssertError($"Fondo A!{column}25", message);
    }

    [Fact]
    public void More_taken_out_than_there_was_is_an_error()
    {
        (Fund()[("B", 25)], Fund()[("C", 25)]) = (-10m, -5m); // 5 before, 10 taken out

        AssertError("Fondo A!C25", "No more can be taken out than there was.");
    }

    [Fact]
    public void A_day_worth_less_than_what_was_put_in_says_so()
    {
        Fund()[("C", 22)] = 995_000m;

        AssertError("Fondo A!C22", "Worth less than what was put in that day: the value before it would be -5,000.");
    }

    [Fact]
    public void A_formula_whose_result_wasnt_saved_is_an_error()
    {
        Fund()[("B", 24)] = new TestWorkbook.Unsaved("100000+100000");
        _budget.Tab("BALANCE PERSONAL ")[("D", 4)] = new TestWorkbook.Unsaved("C4");

        AssertError("Fondo A!B24", "wasn't saved");
        AssertError("BALANCE PERSONAL!D4", "wasn't saved");
    }

    [Fact]
    public void A_record_below_the_tables_end_is_an_error()
    {
        FamilyWealth.Row(Fund(), 29, new DateOnly(2026, 2, 1), 0m, 1_310_000m);

        AssertError("Fondo A!A29", "move it above that line");

        Fund()[("A", 29)] = new TestWorkbook.Blank(); // nor one without its date
        AssertError("Fondo A!A29", "move it above that line");

        Fund()[("B", 29)] = new TestWorkbook.Blank(); // or with only its value
        AssertError("Fondo A!A29", "move it above that line");
    }

    [Fact]
    public void A_note_below_the_tables_end_isnt_a_record()
    {
        Fund()[("A", 29)] = "Una nota";

        Assert.NotNull(Read().Request);
    }

    [Theory]
    [InlineData(0, "1.310.000")] // the value kept as text
    [InlineData(50_000, null)]   // no value
    public void One_that_couldnt_be_read_is_an_error_there_too(int amount, string? value)
    {
        FamilyWealth.Row(Fund(), 29, new DateOnly(2026, 2, 1), amount, 0m);
        Fund()[("C", 29)] = value is null ? new TestWorkbook.Blank() : value;

        AssertError("Fondo A!A29", "move it above that line");
    }

    [Fact]
    public void Todays_values_are_read_and_tomorrows_are_an_error()
    {
        Fund()[("A", 25)] = FamilyWealth.Serial(new DateOnly(2026, 2, 1)); // the family's today, as the net-worth tab's February
        Assert.NotNull(Read().Request);

        Fund()[("A", 25)] = FamilyWealth.Serial(new DateOnly(2026, 2, 2));
        AssertError("Fondo A!A25", "to today (2026-02-01)");
    }

    [Fact]
    public void Dates_out_of_order_are_an_error()
    {
        Fund()[("A", 25)] = FamilyWealth.Serial(new DateOnly(2025, 6, 30));

        AssertError("Fondo A!A25", "the dates must be in order");
    }

    [Theory]
    [InlineData("A", 21)] // no header
    [InlineData("B", 21)]
    [InlineData("C", 21)]
    [InlineData("C", 27)] // no end: the template's closing rows would be read as records
    public void A_tab_without_its_whole_table_is_an_error(string column, int row)
    {
        Fund()[(column, row)] = "Otra cosa";

        AssertError("Fondo A", "Not an account's tab");
    }

    [Fact]
    public void A_tab_with_no_records_is_an_error()
    {
        foreach (var key in Fund().Keys.Where(k => k.Row is >= 22 and <= 25).ToList())
        {
            Fund().Remove(key);
        }

        AssertError("Fondo A", "No records.");
    }

    [Fact]
    public void A_net_worth_value_that_isnt_one_is_an_error()
    {
        _budget.Tab("BALANCE PERSONAL ")[("B", 4)] = "mucho";
        _budget.Tab("BALANCE PERSONAL ")[("C", 4)] = -1m;

        AssertError("BALANCE PERSONAL!B4", "Not a number");
        AssertError("BALANCE PERSONAL!C4", "0 or more");
    }

    [Fact]
    public void A_net_worth_month_after_today_is_an_error() =>
        Assert.Contains(Read(year: 2999).Findings, f => f.IsError && f.Where == "BALANCE PERSONAL!B4" && f.What.Contains("to today", StringComparison.Ordinal));

    [Fact]
    public void A_net_worth_row_must_be_one_with_values()
    {
        _budget.Tab("BALANCE PERSONAL ")[("B", 9)] = 5m; // a second CASA
        AssertError("BALANCE PERSONAL", "2 rows named \"casa\" have values");

        _budget.Tab("BALANCE PERSONAL ")[("A", 4)] = "OTRA";
        AssertError("BALANCE PERSONAL", "0 rows named \"CUENTA A\" have values");
    }

    [Fact]
    public void A_budget_workbook_without_the_net_worth_tab_or_its_months_is_an_error()
    {
        _budget.Tab("BALANCE PERSONAL ").Remove(("F", 2));
        AssertError("BALANCE PERSONAL", "a column per month");

        _budget.Remove("BALANCE PERSONAL ");
        AssertError("BALANCE PERSONAL", "no tab with this name");
    }

    [Theory]
    [InlineData(2026, "before its first value")] // its first value's own day
    [InlineData(2999, "to today")]
    public void Held_since_must_be_before_the_rows_first_value(int year, string message)
    {
        _map = _map with { Rows = [_map.Rows![1] with { HeldSince = new DateOnly(year, 1, 1) }] };

        AssertError("\"casa\" heldSince", message);
    }

    // ---- The accounts file's own problems

    [Fact]
    public void An_entry_without_its_place_or_kind_is_an_error()
    {
        var (tab, row) = (_map.Tabs![0], _map.Rows![0]);
        _map = new AccountMap([tab with { Tab = null }, tab with { Kind = null }, null!], [row with { Row = null }, row with { Kind = null }, null!]);

        var errors = Read().Findings.Where(f => f.IsError).Select(f => f.Where);

        Assert.Equal(["tabs[0]", "tabs[1]", "tabs[2]", "rows[0]", "rows[1]", "rows[2]", "accounts file"], errors);
    }

    [Fact]
    public void An_empty_accounts_file_is_an_error()
    {
        _map = new AccountMap(null, null);

        AssertError("accounts file", "No accounts to import.");
    }

    [Fact]
    public void A_tab_the_workbook_doesnt_have_is_an_error()
    {
        _map = _map with { Tabs = [_map.Tabs![0] with { Tab = "Fondo Z" }] };

        AssertError("Fondo Z", "no tab with this name");
    }

    [Fact]
    public void A_tab_or_row_used_twice_is_an_error()
    {
        _map = new AccountMap([_map.Tabs![0], _map.Tabs[0] with { Name = "Otro" }], [_map.Rows![0], _map.Rows[0] with { Name = "Otra" }]);

        AssertError("Fondo A", "This tab is in the accounts file more than once.");
        AssertError("CUENTA A", "This row is in the accounts file more than once.");

        _map = new AccountMap(null, [_map.Rows![0], _map.Rows[0] with { Row = "Cuenta Á", Name = "Otra" }]); // an accent aside, the same row
        AssertError("CUENTA A", "This row is in the accounts file more than once.");
    }

    [Fact]
    public void Two_accounts_of_one_institution_cant_share_a_name_but_of_two_can()
    {
        FamilyWealth.AccountTab(_investments, "Fondo B");
        var second = _map.Tabs![0] with { Tab = "Fondo B", Name = "FONDO A" };

        _map = _map with { Tabs = [_map.Tabs[0], second with { Institution = "BANCO UNO" }] };
        AssertError("Fondo A", "Two accounts of one institution have this name.");

        _map = _map with { Tabs = [_map.Tabs[0], second with { Institution = "Banco Dos" }] };
        Assert.Equal(4, Read().Request!.Accounts!.Count);
    }

    [Fact]
    public void Settings_the_app_refuses_are_errors()
    {
        var tab = _map.Tabs![0];

        _map = _map with { Tabs = [tab with { Name = " Fondo  " }] };
        Assert.Equal(("Fondo", "Fondo"), (Read().Request!.Accounts![0].Name, Read().Check.Followed[0].Name)); // tidied, everywhere
        _map = _map with { Tabs = [tab with { Name = " " }] };
        AssertError("tabs[0]", "name for an account");
        _map = _map with { Tabs = [tab with { Institution = "Banco\u200B" }] };
        AssertError("tabs[0]", "name for an institution");
        _map = _map with { Tabs = [tab with { Owner = "" }] };
        AssertError("tabs[0]", "member name");
        _map = _map with { Tabs = [tab with { Kind = AccountKind.Debt }] };
        AssertError("tabs[0]", "not a debt or a card");
    }

    private Dictionary<(string Column, int Row), object> Fund() => _investments.Tab("Fondo A");

    private static ImportAccountRecordRequest Record(int year, int month, int day, decimal before, decimal contribution) =>
        new(new DateOnly(year, month, day), before, contribution);

    private void AssertError(string where, string message)
    {
        var result = Read();
        Assert.Null(result.Request);
        Assert.Contains(result.Findings, f => f.IsError && f.Where == where && f.What.Contains(message, StringComparison.Ordinal));
    }

    private WealthReadResult Read(int year = FamilyWealth.Year) =>
        WealthWorkbooks.Read(Workbook.Open(_investments.Save()), Workbook.Open(_budget.Save()), year, _map, _time);
}
