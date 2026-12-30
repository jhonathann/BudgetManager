using System.Globalization;
using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

/// <summary>
/// The database itself enforces the rules in docs/data-model.md, so bad data is rejected even if
/// application code has a bug. Each test runs in a transaction that is rolled back.
/// </summary>
public class ConstraintTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_movement_of_zero_is_rejected()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddMovement(db, amount: 0m);

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_movements_amount");
    }

    [Theory]
    [InlineData("-50000")] // a refund
    [InlineData("0.01")]
    public async Task Positive_and_negative_movements_are_accepted(string amount)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);
        var movement = AddMovement(db, value);

        await db.SaveChangesAsync(Ct);

        db.ChangeTracker.Clear();
        Assert.Equal(value, (await db.Movements.SingleAsync(m => m.Id == movement.Id, Ct)).Amount);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task Income_must_be_positive(string amount)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddIncome(db, decimal.Parse(amount, CultureInfo.InvariantCulture));

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_income_entries_amount");
    }

    [Fact]
    public async Task The_smallest_positive_income_is_accepted()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddIncome(db, 0.01m);

        Assert.Equal(2, await db.SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData("-0.0001")]
    [InlineData("1.0001")]
    public async Task An_allocation_share_outside_0_to_100_percent_is_rejected(string share)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAllocation(db, new DateOnly(2026, 3, 1), decimal.Parse(share, CultureInfo.InvariantCulture));

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_budget_allocations_share");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public async Task Allocation_shares_of_exactly_0_and_100_percent_are_accepted(string share)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAllocation(db, new DateOnly(2026, 3, 1), decimal.Parse(share, CultureInfo.InvariantCulture));

        Assert.Equal(2, await db.SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(31)]
    public async Task An_allocation_month_must_be_the_first_day(int day)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAllocation(db, new DateOnly(2026, 3, day), 0.1m);

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_budget_allocations_month");
    }

    [Fact]
    public async Task Two_active_categories_cannot_share_a_name()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var name = TestData.Unique("Lujos");
        db.Categories.Add(new Category { Name = name });
        await db.SaveChangesAsync(Ct);
        db.Categories.Add(new Category { Name = name });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_categories_name");
    }

    [Theory]
    [InlineData("#5bd46a")] // upper case only: the app stores it so
    [InlineData("verde")]
    public async Task A_member_s_colour_is_written_hash_and_six_upper_case_hex_digits(string color)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        db.Members.Add(new Member { DisplayName = TestData.Unique("Luis"), Color = color });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_members_color");
    }

    [Theory]
    [InlineData("#5bd46a")] // upper case only: the app stores it so
    [InlineData("verde")]
    [InlineData("")]
    public async Task A_category_s_colour_is_written_hash_and_six_upper_case_hex_digits(string color)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        db.Categories.Add(new Category { Name = TestData.Unique("Lujos"), Color = color });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_categories_color");
    }

    [Fact]
    public async Task An_archived_name_can_be_reused()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var name = TestData.Unique("Lujos");
        db.Categories.Add(new Category { Name = name, ArchivedAt = DateTimeOffset.UtcNow });
        db.Categories.Add(new Category { Name = name });

        await db.SaveChangesAsync(Ct);

        Assert.Equal(2, await db.Categories.CountAsync(c => c.Name == name, Ct));
    }

    [Fact]
    public async Task Concept_names_are_unique_within_a_category_only()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var first = new Category { Name = TestData.Unique("Gastos") };
        var second = new Category { Name = TestData.Unique("Viajes") };
        db.Concepts.Add(new Concept { Name = "Otros", Category = first });
        db.Concepts.Add(new Concept { Name = "Otros", Category = second });
        await db.SaveChangesAsync(Ct);

        db.Concepts.Add(new Concept { Name = "Otros", Category = first });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_concepts_category_id_name");
    }

    [Fact]
    public async Task Rubro_names_are_unique_within_a_concept()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        await db.SaveChangesAsync(Ct);

        db.Rubros.Add(new Rubro { Name = rubro.Name, ConceptId = rubro.ConceptId });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_rubros_concept_id_name");
    }

    [Fact]
    public async Task A_rubro_with_movements_cannot_be_deleted()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        var member = TestData.Member(db);
        db.Movements.Add(new Movement { RubroId = rubro.Id, CreatedBy = member.Id, OccurredOn = new DateOnly(2026, 3, 1), Amount = 10_000m });
        await db.SaveChangesAsync(Ct);

        // Forget the loaded movement, as a separate request would, so the database itself must refuse.
        db.ChangeTracker.Clear();
        db.Rubros.Remove(await db.Rubros.SingleAsync(r => r.Id == rubro.Id, Ct));

        await DbAssert.RejectsAsync(db, DbAssert.RestrictViolation, "fk_movements_rubros_rubro_id");
    }

    [Fact]
    public async Task Device_token_hashes_are_unique()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        byte[] hash = [1, 2, 3, 4];
        db.Devices.Add(new Device { Member = member, Name = "Phone", TokenHash = hash, TokenRotatedAt = DateTimeOffset.UtcNow });
        db.Devices.Add(new Device { Member = member, Name = "Laptop", TokenHash = [.. hash], TokenRotatedAt = DateTimeOffset.UtcNow });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_devices_token_hash");
    }

    [Fact]
    public async Task A_retired_token_is_recorded_only_once()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        var device = new Device { Member = member, Name = "Phone", TokenHash = [21], TokenRotatedAt = DateTimeOffset.UtcNow };
        db.Devices.Add(device);
        db.RetiredDeviceTokens.Add(new RetiredDeviceToken { TokenHash = [22], DeviceId = device.Id, RetiredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        db.RetiredDeviceTokens.Add(new RetiredDeviceToken { TokenHash = [22], DeviceId = device.Id, RetiredAt = DateTimeOffset.UtcNow });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "pk_device_retired_tokens");
    }

    [Fact]
    public async Task A_device_with_retired_tokens_cannot_be_deleted()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        var device = new Device { Member = member, Name = "Phone", TokenHash = [31], TokenRotatedAt = DateTimeOffset.UtcNow };
        db.Devices.Add(device);
        db.RetiredDeviceTokens.Add(new RetiredDeviceToken { TokenHash = [32], DeviceId = device.Id, RetiredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        db.Devices.Remove(await db.Devices.SingleAsync(d => d.Id == device.Id, Ct));

        await DbAssert.RejectsAsync(db, DbAssert.RestrictViolation, "fk_device_retired_tokens_devices_device_id");
    }

    [Fact]
    public async Task Pending_token_hashes_are_unique()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        db.Devices.Add(new Device { Member = member, Name = "Phone", TokenHash = [41], PendingTokenHash = [42], TokenRotatedAt = DateTimeOffset.UtcNow });
        db.Devices.Add(new Device { Member = member, Name = "Laptop", TokenHash = [43], PendingTokenHash = [42], TokenRotatedAt = DateTimeOffset.UtcNow });

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_devices_pending_token_hash");
    }

    [Theory]
    [InlineData(true, false)]  // revoked without a reason
    [InlineData(false, true)]  // a reason without being revoked
    public async Task A_revocation_reason_is_set_exactly_when_the_device_is_revoked(bool revoked, bool withReason)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        db.Devices.Add(new Device
        {
            Member = member,
            Name = "Phone",
            TokenHash = [51],
            TokenRotatedAt = DateTimeOffset.UtcNow,
            RevokedAt = revoked ? DateTimeOffset.UtcNow : null,
            RevokedReason = withReason ? RevocationReason.Admin : null,
        });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_devices_revoked_reason_set");
    }

    [Fact]
    public async Task Unknown_revocation_reasons_are_rejected_even_from_raw_sql()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = TestData.Member(db);
        var device = new Device { Member = member, Name = "Phone", TokenHash = [61], TokenRotatedAt = DateTimeOffset.UtcNow };
        db.Devices.Add(device);
        await db.SaveChangesAsync(Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE devices SET revoked_at = now(), revoked_reason = {"stolen"} WHERE id = {device.Id}", Ct));

        Assert.Equal("ck_devices_revoked_reason", error.ConstraintName);
    }

    [Fact]
    public async Task Enum_columns_reject_unknown_values_even_from_raw_sql()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO members (id, display_name, role, color) VALUES ({Guid.CreateVersion7()}, {TestData.Unique("x")}, {"superuser"}, '#5BD46A')", Ct));

        Assert.Equal(DbAssert.CheckViolation, error.SqlState);
        Assert.Equal("ck_members_role", error.ConstraintName);
    }

    [Fact]
    public async Task A_category_s_kind_is_one_of_the_three_even_from_raw_sql()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO categories (id, name, sort_order, color, kind) VALUES ({Guid.CreateVersion7()}, {TestData.Unique("x")}, 0, '#5BD46A', {"weekly"})", Ct));

        Assert.Equal(DbAssert.CheckViolation, error.SqlState);
        Assert.Equal("ck_categories_kind", error.ConstraintName);
    }

    [Theory]
    [InlineData("-0.01", "100")]     // a value below nothing, even with money put in after
    [InlineData("100", "-100.01")]  // more taken out than there was
    public async Task An_account_record_never_leaves_the_value_below_nothing(string valueBefore, string contribution)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAccountEntry(db, AddAccount(db), new(2026, 3, 1), Amount(valueBefore), Amount(contribution));

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, decimal.Parse(valueBefore, CultureInfo.InvariantCulture) < 0m
            ? "ck_account_entries_value_before" : "ck_account_entries_value_after");
    }

    [Theory]
    [InlineData("0", "0")]         // noted empty
    [InlineData("0", "500")]       // the first money in
    [InlineData("100", "-100")]    // everything taken out
    public async Task An_account_record_may_note_nothing_or_take_everything_out(string valueBefore, string contribution)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAccountEntry(db, AddAccount(db), new(2026, 3, 1), Amount(valueBefore), Amount(contribution));

        Assert.Equal(3, await db.SaveChangesAsync(Ct)); // the member, the account and the record
    }

    [Fact]
    public async Task An_account_has_at_most_one_record_a_day()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var account = AddAccount(db);
        AddAccountEntry(db, account, new(2026, 3, 1), 100m, 0m);
        AddAccountEntry(db, AddAccount(db), new(2026, 3, 1), 100m, 0m); // another account, the same day
        await db.SaveChangesAsync(Ct);
        AddAccountEntry(db, account, new(2026, 3, 1), 200m, 0m);

        await DbAssert.RejectsAsync(db, DbAssert.UniqueViolation, "ix_account_entries_account_id_recorded_on");
    }

    [Fact]
    public async Task An_account_with_records_cannot_be_deleted()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var account = AddAccount(db);
        AddAccountEntry(db, account, new(2026, 3, 1), 100m, 0m);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM accounts WHERE id = {account.Id}", Ct));

        Assert.Equal(DbAssert.RestrictViolation, error.SqlState);
    }

    [Theory]
    [InlineData(2, 100, "ck_split_calculations_month")]
    [InlineData(1, 0, "ck_split_parts_amount")]
    public async Task A_split_calculation_is_for_a_month_and_its_parts_above_0(int day, int part, string constraint)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        db.SplitCalculations.Add(new SplitCalculation
        {
            Month = new(2026, 12, day),
            CalculatedBy = TestData.Member(db).Id,
            Parts = { new SplitPart { AccountId = AddAccount(db).Id, Amount = part } },
        });

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, constraint);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task A_fixed_monthly_contribution_is_positive_when_there_is_one(string amount)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        AddAccount(db).FixedMonthlyContribution = Amount(amount);

        await DbAssert.RejectsAsync(db, DbAssert.CheckViolation, "ck_accounts_fixed_monthly_contribution");
    }

    [Theory]
    [InlineData(AccountKind.Savings)]
    [InlineData(AccountKind.Asset)]
    [InlineData(AccountKind.Debt)]
    public async Task The_wealth_kinds_are_accepted(AccountKind kind)
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var account = AddAccount(db);
        account.Kind = kind;
        account.FixedMonthlyContribution = 0.01m;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        Assert.Equal(kind, (await db.Accounts.SingleAsync(a => a.Id == account.Id, Ct)).Kind);
    }

    [Fact]
    public async Task An_account_s_kind_is_one_of_the_listed_even_from_raw_sql()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO accounts (id, name, kind) VALUES ({Guid.CreateVersion7()}, {TestData.Unique("x")}, {"brokerage"})", Ct));

        Assert.Equal(DbAssert.CheckViolation, error.SqlState);
        Assert.Equal("ck_accounts_kind", error.ConstraintName);
    }

    private static decimal Amount(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static Account AddAccount(BudgetDbContext db)
    {
        var account = new Account { Name = TestData.Unique("Fondo"), Kind = AccountKind.Investment, FollowsReturn = true };
        db.Accounts.Add(account);
        return account;
    }

    private static void AddAccountEntry(BudgetDbContext db, Account account, DateOnly on, decimal valueBefore, decimal contribution)
    {
        var member = db.ChangeTracker.Entries<Member>().Select(e => e.Entity).FirstOrDefault() ?? TestData.Member(db);
        db.AccountEntries.Add(new AccountEntry { AccountId = account.Id, RecordedOn = on, ValueBefore = valueBefore, Contribution = contribution, CreatedBy = member.Id });
    }

    private static Movement AddMovement(BudgetDbContext db, decimal amount)
    {
        var rubro = TestData.Rubro(db);
        var member = TestData.Member(db);
        var movement = new Movement { RubroId = rubro.Id, CreatedBy = member.Id, OccurredOn = new DateOnly(2026, 3, 1), Amount = amount };
        db.Movements.Add(movement);
        return movement;
    }

    private static void AddIncome(BudgetDbContext db, decimal amount)
    {
        var member = TestData.Member(db);
        db.IncomeEntries.Add(new IncomeEntry { CreatedBy = member.Id, ReceivedOn = new DateOnly(2026, 3, 1), Amount = amount });
    }

    private static void AddAllocation(BudgetDbContext db, DateOnly month, decimal share)
    {
        var category = new Category { Name = TestData.Unique("Viajes") };
        db.Categories.Add(category);
        db.BudgetAllocations.Add(new BudgetAllocation { Month = month, CategoryId = category.Id, Share = share });
    }
}
