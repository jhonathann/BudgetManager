using Microsoft.Extensions.Time.Testing;
using Teddy.Contracts.Wealth;
using Teddy.Domain.Accounts;
using Teddy.Domain.Refusals;
using Teddy.Domain.Wealth;
using Teddy.Infrastructure.Persistence;
using Teddy.Infrastructure.Wealth;

namespace Teddy.Infrastructure.Tests.Wealth;

/// <summary>«Patrimonio»'s reads (D35, #178), each test on a fresh database. Names and amounts are made up (D12).</summary>
public class WealthOverviewTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Every_account_shows_its_latest_value_and_net_worth_takes_what_is_owed_off()
    {
        await using var db = await FreshAsync();
        var bank = await TestData.SavedAccountAsync(db, "Ahorros banco", AccountKind.Bank, Ct, institution: "Banco");
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 1, 31), 1_000m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 3, 31), 1_200m, -200m, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 2, 28), 1_100m, 0m, Ct); // noted last, not the latest
        var card = await TestData.SavedAccountAsync(db, "Tarjeta", AccountKind.CreditCard, Ct);
        await TestData.SavedAccountEntryAsync(db, card, new(2026, 3, 31), 300m, 0m, Ct);
        var loan = await TestData.SavedAccountAsync(db, "Préstamo carro", AccountKind.Debt, Ct);
        await TestData.SavedAccountEntryAsync(db, loan, new(2026, 3, 31), 5_000m, 0m, Ct);
        var flat = await TestData.SavedAccountAsync(db, "Apartamento", AccountKind.Asset, Ct);
        await TestData.SavedAccountEntryAsync(db, flat, new(2026, 3, 15), 200_000m, 0m, Ct);
        var closed = await TestData.SavedAccountAsync(db, "Fondo cerrado", AccountKind.Savings, Ct, archived: true);
        await TestData.SavedAccountEntryAsync(db, closed, new(2026, 1, 31), 0m, 500m, Ct); // still counts: it holds 500
        await TestData.SavedAccountAsync(db, "Efectivo", AccountKind.Cash, Ct); // no record yet

        var wealth = await Overview(db).ReadAsync(Ct);

        Assert.Equal(1_000m - 300m - 5_000m + 200_000m + 500m, wealth.NetWorth);
        Assert.Equal(
            [
                ("Ahorros banco", AccountKind.Bank, false, (DateOnly?)new DateOnly(2026, 3, 31), 1_000m),
                ("Apartamento", AccountKind.Asset, false, new DateOnly(2026, 3, 15), 200_000m),
                ("Efectivo", AccountKind.Cash, false, null, 0m),
                ("Fondo cerrado", AccountKind.Savings, true, new DateOnly(2026, 1, 31), 500m),
                ("Préstamo carro", AccountKind.Debt, false, new DateOnly(2026, 3, 31), 5_000m),
                ("Tarjeta", AccountKind.CreditCard, false, new DateOnly(2026, 3, 31), 300m),
            ],
            wealth.Accounts.Select(a => (a.Name, a.Kind, a.Archived, a.LatestOn, a.Value)));
        Assert.All(wealth.Accounts, a => Assert.Null(a.Returns)); // none is followed
        Assert.Equal(new ReturnsResponse(0m, 0m, 0m, null, null, null, null, null, null), wealth.Followed);
        Assert.Empty(wealth.FollowedGroups);
    }

    [Fact]
    public async Task Followed_accounts_show_what_they_earned_alone_by_group_and_all_together()
    {
        await using var db = await FreshAsync();
        var fondora1 = await TestData.SavedAccountAsync(db, "Fondora 1", AccountKind.Investment, Ct, institution: "Fondora", followed: true);
        var fondora2 = await TestData.SavedAccountAsync(db, "Fondora 2", AccountKind.Pension, Ct, institution: "fondora", followed: true); // the same group
        var cdt = await TestData.SavedAccountAsync(db, "CDT", AccountKind.Investment, Ct, institution: "Banco", followed: true);
        var loose = await TestData.SavedAccountAsync(db, "Fondo suelto", AccountKind.Savings, Ct, followed: true);
        var current = await TestData.SavedAccountAsync(db, "Cuenta", AccountKind.Bank, Ct, institution: "Banco"); // not followed
        var closed = await TestData.SavedAccountAsync(db, "Aaa cerrado", AccountKind.Investment, Ct, institution: "Zeta", followed: true, archived: true); // first by name, its group last but one
        var fresh = await TestData.SavedAccountAsync(db, "Nuevo", AccountKind.Investment, Ct, institution: "Banco", followed: true); // no record yet
        (Guid Account, AccountRecord Record)[] records =
        [
            (fondora1, new(new(2025, 6, 1), 0m, 1_000m)), (fondora1, new(new(2026, 1, 1), 1_050m, 0m)), (fondora1, new(new(2026, 7, 1), 1_100m, 0m)),
            (fondora2, new(new(2026, 1, 1), 0m, 2_000m)), (fondora2, new(new(2026, 7, 1), 2_050m, 0m)),
            (cdt, new(new(2026, 1, 1), 0m, 500m)), (cdt, new(new(2026, 7, 1), 510m, 0m)),
            (loose, new(new(2026, 3, 1), 0m, 100m)), (loose, new(new(2026, 7, 1), 101m, 0m)),
            (current, new(new(2026, 7, 1), 999m, 0m)),
            (closed, new(new(2026, 1, 1), 0m, 300m)), (closed, new(new(2026, 4, 1), 330m, -330m)), // all taken out, then archived
        ];
        foreach (var (account, record) in records)
        {
            await TestData.SavedAccountEntryAsync(db, account, record.On, record.ValueBefore, record.Contribution, Ct);
        }

        var wealth = await Overview(db).ReadAsync(Ct);

        Assert.Equal(
            [("Banco", 500m, 510m), ("Fondora", 3_000m, 3_150m), ("Zeta", -30m, 0m), (null, 100m, 101m)], // by institution, the ones without one last
            wealth.FollowedGroups.Select(g => (g.Institution, g.Returns.PutIn, g.Returns.Value)));
        Assert.Equal([[cdt, fresh], [fondora1, fondora2], [closed], [loose]], wealth.FollowedGroups.Select(g => g.AccountIds)); // in the accounts' order
        Assert.Equal(Figures(Of(fondora1), Of(fondora2)), wealth.FollowedGroups[1].Returns);
        Assert.Equal(Figures(Of(closed), Of(cdt), Of(loose), Of(fresh), Of(fondora1), Of(fondora2)), wealth.Followed); // archived too; the bank account isn't followed
        Assert.Equal((3_600m - 30m, 3_761m, 161m + 30m), (wealth.Followed.PutIn, wealth.Followed.Value, wealth.Followed.Gain)); // the closed one took out 30 more than it put in
        Assert.Equal(new ReturnsResponse(0m, 0m, 0m, null, null, null, null, null, null), wealth.Accounts.Single(a => a.Id == fresh).Returns);
        Assert.NotNull(wealth.Followed.Xirr);
        Assert.NotNull(wealth.Followed.RecentXirr); // Fondora 1 goes back six months with money in it
        var listed = wealth.Accounts.ToDictionary(a => a.Name);
        Assert.Equal(Figures(Of(fondora1)), listed["Fondora 1"].Returns);
        Assert.Null(listed["Cuenta"].Returns);
        Assert.Equal(1_100m + 2_050m + 510m + 101m + 999m, wealth.NetWorth);

        IEnumerable<AccountRecord> Of(Guid account) => records.Where(r => r.Account == account).Select(r => r.Record);
    }

    [Fact]
    public async Task An_account_s_page_has_its_records_oldest_first_and_its_figures()
    {
        await using var db = await FreshAsync();
        var member = await TestData.SavedMemberAsync(db, Ct);
        var fund = await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, institution: "Fondora", followed: true);
        var later = await TestData.SavedAccountEntryAsync(db, fund, new(2026, 3, 1), 1_020m, 480m, Ct);
        var first = await TestData.SavedAccountEntryAsync(db, fund, new(2026, 1, 1), 0m, 1_000m, Ct);
        var other = await TestData.SavedAccountAsync(db, "Otro", AccountKind.Bank, Ct);
        await TestData.SavedAccountEntryAsync(db, other, new(2026, 2, 1), 9m, 0m, Ct); // another account's

        var page = await Overview(db).AccountAsync(fund, Ct);

        Assert.Equal(("Fondo", "Fondora", true, (DateOnly?)new DateOnly(2026, 3, 1), 1_500m), (page.Account.Name, page.Account.Institution, page.Account.FollowsReturn, page.Account.LatestOn, page.Account.Value));
        Assert.Equal(
            [(first, new DateOnly(2026, 1, 1), 0m, 1_000m, 1_000m, member), (later, new DateOnly(2026, 3, 1), 1_020m, 480m, 1_500m, member)],
            page.Entries.Select(e => (e.Entry.Id, e.Entry.RecordedOn, e.Entry.ValueBefore, e.Entry.Contribution, e.Entry.ValueAfter, e.Entry.CreatedBy)));
        Assert.All(page.Entries, e => Assert.NotEqual(default, e.Entry.CreatedAt));
        AccountRecord[] history = [new(new(2026, 1, 1), 0m, 1_000m), new(new(2026, 3, 1), 1_020m, 480m)];
        Assert.Equal(Figures(history), page.Account.Returns);
        var toDate = Returns.ByRecord(history);
        Assert.Equal([(0m, toDate[0].ToDate.Xirr, null, null), (20m, toDate[1].ToDate.Xirr, 20m, 0.02m)], page.Entries.Select(e => (e.Gain!.Value, e.Xirr, e.Change, e.ChangeShare))); // what it had earned by each
        Assert.NotNull(page.Entries[1].Xirr);
    }

    [Fact]
    public async Task An_account_s_page_has_its_months_and_an_account_not_followed_no_figures_by_record()
    {
        await using var db = await FreshAsync();
        var bank = await TestData.SavedAccountAsync(db, "Banco", AccountKind.Bank, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 2, 10), 300m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 3, 31), 450m, 0m, Ct);
        var overview = new WealthOverview(db, new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 3, 0, 0, TimeSpan.Zero))); // still 30 April in Bogotá

        var page = await overview.AccountAsync(bank, Ct);

        Assert.Equal([new DateOnly(2026, 2, 10), new DateOnly(2026, 3, 31)], page.Entries.Select(e => e.Entry.RecordedOn)); // every record, still
        Assert.All(page.Entries, e => Assert.Equal((null, null, null, null), (e.Gain, e.Xirr, e.Change, e.ChangeShare)));
        Assert.Equal(
            [new InvestedMonthResponse(new(2026, 2, 1), 300m, 300m), new InvestedMonthResponse(new(2026, 3, 1), 300m, 450m), new InvestedMonthResponse(new(2026, 4, 1), 300m, 450m)],
            page.Months);
        Assert.Empty((await overview.AccountAsync(await TestData.SavedAccountAsync(db, "Vacía", AccountKind.Cash, Ct), Ct)).Months);
    }

    [Fact]
    public async Task An_account_that_isn_t_there_is_not_found()
    {
        await using var db = await FreshAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Overview(db).AccountAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task Net_worth_is_given_at_each_month_s_end_and_each_account_s_value_at_this_month_s_start()
    {
        await using var db = await FreshAsync();
        var bank = await TestData.SavedAccountAsync(db, "Banco", AccountKind.Bank, Ct);
        var loan = await TestData.SavedAccountAsync(db, "Préstamo", AccountKind.Debt, Ct);
        var fresh = await TestData.SavedAccountAsync(db, "Nueva", AccountKind.Cash, Ct);
        var wallet = await TestData.SavedAccountAsync(db, "Billetera", AccountKind.Cash, Ct);
        await TestData.SavedAccountEntryAsync(db, wallet, new(2026, 3, 20), 500m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, wallet, new(2026, 4, 1), 700m, 0m, Ct); // the 1st is this month's
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 1, 15), 1_000m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, loan, new(2026, 2, 10), 300m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 3, 31), 1_500m, 0m, Ct); // a month's last day counts in it
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 4, 5), 1_550m, 50m, Ct);
        await TestData.SavedAccountEntryAsync(db, fresh, new(2026, 4, 2), 80m, 0m, Ct);
        var overview = new WealthOverview(db, new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 3, 0, 0, TimeSpan.Zero))); // still 30 April in Bogotá

        var wealth = await overview.ReadAsync(Ct);

        Assert.Equal(
            [(new DateOnly(2026, 1, 1), 1_000m), (new DateOnly(2026, 2, 1), 700m), (new DateOnly(2026, 3, 1), 1_200m + 500m), (new DateOnly(2026, 4, 1), 1_600m - 300m + 80m + 700m)],
            wealth.Months.Select(m => (m.Month, m.NetWorth)));
        var listed = wealth.Accounts.ToDictionary(a => a.Name, a => a.ValueAtMonthStart);
        Assert.Equal((1_500m, 300m, (decimal?)null, 500m), (listed["Banco"], listed["Préstamo"], listed["Nueva"], listed["Billetera"])); // what each had when April began
        Assert.Equal(1_500m, (await overview.AccountAsync(bank, Ct)).Account.ValueAtMonthStart);
    }

    [Fact]
    public async Task The_followed_accounts_put_in_and_value_are_given_at_each_month_s_end_archived_ones_too()
    {
        await using var db = await FreshAsync();
        var fund = await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, followed: true);
        var closed = await TestData.SavedAccountAsync(db, "Cerrado", AccountKind.Investment, Ct, followed: true, archived: true);
        var bank = await TestData.SavedAccountAsync(db, "Banco", AccountKind.Bank, Ct); // not followed: not counted
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 1, 5), 9_000m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, closed, new(2026, 2, 1), 0m, 300m, Ct);
        await TestData.SavedAccountEntryAsync(db, closed, new(2026, 3, 1), 310m, -310m, Ct); // all taken out
        await TestData.SavedAccountEntryAsync(db, fund, new(2026, 3, 10), 0m, 1_000m, Ct);
        var overview = new WealthOverview(db, new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 3, 0, 0, TimeSpan.Zero))); // still 30 April in Bogotá

        var wealth = await overview.ReadAsync(Ct);

        Assert.Equal(
            [
                new InvestedMonthResponse(new(2026, 2, 1), 300m, 300m),
                new InvestedMonthResponse(new(2026, 3, 1), 300m - 310m + 1_000m, 1_000m),
                new InvestedMonthResponse(new(2026, 4, 1), 990m, 1_000m),
            ],
            wealth.FollowedMonths);
    }

    [Fact]
    public async Task The_budget_s_month_is_added_up_for_each_account_its_rubros_feed()
    {
        await using var db = await FreshAsync();
        var fund = await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, followed: true);
        var pension = await TestData.SavedAccountAsync(db, "Pensión", AccountKind.Pension, Ct, followed: true);
        var savings = await TestData.SavedCategoryAsync(db, "Ahorro", 0, Ct, kind: Domain.Categories.CategoryKind.Savings);
        var monthly = await TestData.SavedRubroAsync(db, savings, "Fondos", "Aporte mensual", Ct, account: fund);
        var extra = await TestData.SavedRubroAsync(db, savings, "Fondos", "Extra", Ct, order: 1, archived: true, account: fund); // archived: its movements still count
        var retirement = await TestData.SavedRubroAsync(db, savings, "Fondos", "Retiro", Ct, order: 2, account: pension);
        var loose = await TestData.SavedRubroAsync(db, savings, "Fondos", "Suelto", Ct, order: 3); // feeds no account
        await TestData.SavedMovementAsync(db, monthly, new(2026, 11, 1), 700_000m, Ct);
        await TestData.SavedMovementAsync(db, monthly, new(2026, 11, 30), -50_000m, Ct); // a refund
        await TestData.SavedMovementAsync(db, extra, new(2026, 11, 15), 200_000m, Ct);
        await TestData.SavedMovementAsync(db, monthly, new(2026, 12, 1), 700_000m, Ct); // another month
        await TestData.SavedMovementAsync(db, retirement, new(2026, 10, 31), 300_000m, Ct); // another month
        await TestData.SavedMovementAsync(db, retirement, new(2026, 11, 20), 100_000m, Ct);
        await TestData.SavedMovementAsync(db, loose, new(2026, 11, 5), 90_000m, Ct);

        var november = await Overview(db).LoggedContributionsAsync(new DateOnly(2026, 11, 1), Ct);

        Assert.Equal(new[] { new LoggedContributionResponse(fund, 850_000m), new LoggedContributionResponse(pension, 100_000m) }.OrderBy(c => c.AccountId), november); // each once, by id
        Assert.Equal([new LoggedContributionResponse(pension, 300_000m)], await Overview(db).LoggedContributionsAsync(new DateOnly(2026, 10, 1), Ct));
        Assert.Empty(await Overview(db).LoggedContributionsAsync(new DateOnly(2026, 9, 1), Ct));
    }

    [Fact]
    public async Task A_day_s_records_are_every_account_s_on_that_day()
    {
        await using var db = await FreshAsync();
        var fund = await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, followed: true);
        var bank = await TestData.SavedAccountAsync(db, "Banco", AccountKind.Bank, Ct);
        await TestData.SavedAccountEntryAsync(db, fund, new(2026, 11, 30), 1_000m, 500m, Ct);
        await TestData.SavedAccountEntryAsync(db, bank, new(2026, 11, 30), 9_000m, 0m, Ct);
        await TestData.SavedAccountEntryAsync(db, fund, new(2026, 12, 10), 1_600m, 0m, Ct); // another day

        var day = await Overview(db).DayAsync(new DateOnly(2026, 11, 30), Ct);

        Assert.Equal(new[] { new AccountDayRecordResponse(fund, 1_000m, 500m), new AccountDayRecordResponse(bank, 9_000m, 0m) }.OrderBy(r => r.AccountId), day);
        Assert.Empty(await Overview(db).DayAsync(new DateOnly(2026, 12, 1), Ct));
    }

    [Fact]
    public async Task No_record_means_no_months()
    {
        await using var db = await FreshAsync();
        await TestData.SavedAccountAsync(db, "Banco", AccountKind.Bank, Ct);

        var wealth = await Overview(db).ReadAsync(Ct);

        Assert.Empty(wealth.Months);
        Assert.Empty(wealth.FollowedMonths);
    }

    private WealthOverview Overview(BudgetDbContext db) => new(db, _time);

    [Fact]
    public async Task A_followed_account_with_a_year_of_records_has_its_volatility_since_the_start_and_over_the_last_twelve_months()
    {
        await using var db = await FreshAsync();
        var fund = await TestData.SavedAccountAsync(db, "Fondo", AccountKind.Investment, Ct, followed: true);
        var value = 1_000m;
        for (var i = 0; i < 20; i++) // ups and downs of 10% at first, then of 2%
        {
            value *= 1m + ((i % 2 == 0 ? 1 : -1) * (i < 6 ? 0.1m : 0.02m));
            value = Math.Round(value, 2);
            await TestData.SavedAccountEntryAsync(db, fund, new DateOnly(2025, 1, 5).AddMonths(i), value, 0m, Ct);
        }

        var returns = (await Overview(db).ReadAsync(Ct)).Followed;

        Assert.InRange(returns.Volatility!.Value, 0.19m, 0.23m);
        Assert.InRange(returns.TwelveMonthsVolatility!.Value, 0.06m, 0.08m);
    }

    private static ReturnsResponse Figures(params IEnumerable<AccountRecord>[] accounts)
    {
        var figures = Returns.Pooled(accounts);
        return new(figures.PutIn, figures.Value, figures.Gain, figures.GainShare, figures.Xirr, Returns.RecentXirr(accounts), Returns.TwelveMonthsXirr(accounts),
            Returns.Volatility(accounts), Returns.TwelveMonthsVolatility(accounts));
    }

    private async Task<BudgetDbContext> FreshAsync() => new(BudgetDatabase.CreateOptions(await postgres.CreateDatabaseAsync()));
}
