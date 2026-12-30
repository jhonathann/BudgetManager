using BudgetManager.Contracts.Import;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;
using BudgetManager.Infrastructure.Import;
using Microsoft.Extensions.Time.Testing;

namespace BudgetManager.Infrastructure.Tests.Import;

/// <summary>The wealth import file's checks (#182), before the database is touched. Names and amounts are made up (D12).</summary>
public class WealthImportFileTests
{
    /// <summary>1 January 2026 for the family, already the 2nd in UTC: a record dated the 2nd is tomorrow's.</summary>
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 2, 4, 59, 0, TimeSpan.Zero));

    [Fact]
    public void A_valid_file_is_read_as_the_app_keeps_it_each_accounts_records_oldest_first()
    {
        var file = Checked(Account(0, a => a with { Name = " Fondo A ", Institution = "Banco Uno ", Owner = " Ana" }));

        Assert.Equal(
            [("Fondo A", AccountKind.Investment, "Banco Uno", "accounts[0].owner", "Ana", true), ("Casa", AccountKind.Asset, null, "accounts[1].owner", null, false)],
            file.Select(a => (a.Name, a.Kind, a.Institution, a.OwnerField, a.Owner, a.FollowsReturn)));
        Assert.Equal(
            [new AccountRecord(new(2025, 1, 1), 0m, 1_000_000m), new AccountRecord(new(2025, 7, 1), 1_050_000.5m, -50_000.5m), new AccountRecord(new(2026, 1, 1), 1_100_000m, 0m)],
            file[0].Records);
        Assert.Equal([new AccountRecord(new(2026, 1, 1), 300_000_000m, 0m)], file[1].Records);
    }

    [Theory]
    [InlineData("Banco Uno", "Banco Dos")]
    [InlineData(null, "Banco Uno")]
    public void Two_institutions_may_each_have_an_account_with_one_name(string? one, string? other)
    {
        var account = WealthImportSamples.Valid().Accounts![0];

        Assert.Equal(2, Checked(new WealthImportRequest([account with { Institution = one }, account with { Institution = other }])).Count);
    }

    public static TheoryData<string, string, WealthImportRequest> Refused => new()
    {
        { "accounts", "Missing.", new(null) },
        { "accounts", "List at least one account.", new([]) },
        { "accounts[1]", "Missing.", new([WealthImportSamples.Valid().Accounts![0], null!]) },
        { "accounts[0].name", "A name for an account needs 1 to 100 characters, none of them hidden (control or zero-width characters).", Account(0, a => a with { Name = null }) },
        { "accounts[0].kind", "Missing.", Account(0, a => a with { Kind = null }) },
        { "accounts[0].institution", "A name for an institution needs 1 to 100 characters, none of them hidden (control or zero-width characters).", Account(0, a => a with { Institution = "Banco\nUno" }) },
        { "accounts[0].owner", "A member name needs 1 to 100 characters, none of them hidden (control or zero-width characters).", Account(0, a => a with { Owner = " " }) },
        { "accounts[0].followsReturn", "Missing.", Account(0, a => a with { FollowsReturn = null }) },
        { "accounts[0].followsReturn", "Only an account the family has can have its return followed, not a debt or a card.", Account(0, a => a with { Kind = AccountKind.Debt }) },
        { "accounts[1].name", "Another account of its institution is named 'FONDO A' (upper and lower case count as the same).", Account(1, a => a with { Name = "FONDO A", Institution = "banco uno" }) },
        { "accounts[0].records", "Missing.", Account(0, a => a with { Records = null }) },
        { "accounts[0].records", "List at least one record.", Account(0, a => a with { Records = [] }) },
        { "accounts[1].records[0]", "Missing.", Account(1, a => a with { Records = [null!] }) },
        { "accounts[1].records[0].recordedOn", "Missing.", Record(1, r => r with { RecordedOn = null }) },
        { "accounts[1].records[0].recordedOn", "A date from 2000-01-01 to today (2026-01-01).", Record(1, r => r with { RecordedOn = new(2026, 1, 2) }) },
        { "accounts[0].records[1].recordedOn", "Its account has another record on 2025-01-01: at most one a day.", Account(0, a => a with { Records = [a.Records![0], a.Records[0]] }) },
        { "accounts[1].records[0].valueBefore", "Missing.", Record(1, r => r with { ValueBefore = null }) },
        { "accounts[1].records[0].valueBefore", "A value is 0 or more (for a debt or a card, what is owed).", Record(1, r => r with { ValueBefore = -1m }) },
        { "accounts[1].records[0].valueBefore", "An amount has at most 2 decimals and 12 digits before them.", Record(1, r => r with { ValueBefore = 0.001m }) },
        { "accounts[1].records[0].contribution", "Missing.", Record(1, r => r with { Contribution = null }) },
        { "accounts[1].records[0].contribution", "Only an account whose return is followed has contributions: note just its value.", Record(1, r => r with { Contribution = 1m }) },
        { "accounts[0].records[0].contribution", "No more can be taken out than there was.", Record(0, r => r with { Contribution = -1m }) },
    };

    [Theory]
    [MemberData(nameof(Refused), DisableDiscoveryEnumeration = true)]
    public void The_first_problem_is_refused_where_it_is(string field, string message, WealthImportRequest file)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => Checked(file));

        Assert.Equal((field, message), (refusal.Field, refusal.Message));
    }

    private IReadOnlyList<CheckedAccount> Checked(WealthImportRequest file) => WealthImportFile.Checked(file, _time);

    /// <summary>The sample file with one account changed.</summary>
    private static WealthImportRequest Account(int index, Func<ImportAccountRequest, ImportAccountRequest> change) =>
        new([.. WealthImportSamples.Valid().Accounts!.Select((a, i) => i == index ? change(a) : a)]);

    /// <summary>The sample file with one account's first record changed.</summary>
    private static WealthImportRequest Record(int index, Func<ImportAccountRecordRequest, ImportAccountRecordRequest> change) =>
        Account(index, a => a with { Records = [change(a.Records![0]), .. a.Records.Skip(1)] });
}
