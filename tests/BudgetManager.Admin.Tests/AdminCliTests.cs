using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Admin.Tests;

/// <summary>Runs the admin commands against a fresh database each, exactly as on the server.</summary>
public class AdminCliTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrate_brings_a_new_database_up_to_date_and_then_has_nothing_to_do()
    {
        var database = new Npgsql.NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"new_{Guid.NewGuid():N}" }.ConnectionString;

        var first = await RunAsync(database, "migrate");
        var second = await RunAsync(database, "migrate");

        Assert.Equal(AdminCli.Success, first.ExitCode);
        Assert.Matches(@"^The database is up to date\. Pending when this run started \(\d+\): \d{14}_InitialSchema, ", first.Output);
        Assert.Equal((AdminCli.Success, "The database is up to date."), (second.ExitCode, second.Output.TrimEnd()));
        Assert.Empty(first.Error + second.Error);
    }

    [Fact]
    public async Task Migrate_refuses_a_database_ahead_of_this_version()
    {
        var database = await postgres.CreateDatabaseAsync();
        await using (var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database)))
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO \"__EFMigrationsHistory\" (migration_id, product_version) VALUES ('29991231000000_FromANewerVersion', '10.0.0')", Ct);
        }

        var (exitCode, output, error) = await RunAsync(database, "migrate");

        Assert.Equal(AdminCli.DatabaseAhead, exitCode);
        Assert.Empty(output);
        Assert.Contains("29991231000000_FromANewerVersion", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_database_that_cannot_be_reached_is_one_line_and_exit_code_3()
    {
        var (exitCode, output, error) = await RunAsync("Host=127.0.0.1;Port=1;Database=budget;Username=budget;Password=made-up;Timeout=1", "migrate");

        Assert.Equal(AdminCli.DatabaseError, exitCode);
        Assert.Empty(output);
        Assert.StartsWith("Database error: ", error, StringComparison.Ordinal);
        Assert.Single(error.TrimEnd().Split('\n'));
        Assert.DoesNotContain("made-up", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bootstrap_admin_prints_a_pairing_code()
    {
        var (exitCode, output, error) = await RunAsync(await postgres.CreateDatabaseAsync(), "bootstrap-admin", "Ana");

        Assert.Equal(AdminCli.Success, exitCode);
        Assert.Matches(@"^Pairing code for Ana: [0-9A-Z]{4}-[0-9A-Z]{4}\r?\nValid until \d{4}-\d{2}-\d{2} \d{2}:\d{2} UTC", output);
        Assert.Empty(error);
    }

    [Fact]
    public async Task A_second_bootstrap_is_refused()
    {
        var database = await postgres.CreateDatabaseAsync();
        await RunAsync(database, "bootstrap-admin", "Ana");

        var (exitCode, output, error) = await RunAsync(database, "bootstrap-admin", "Luis");

        Assert.Equal(AdminCli.Refused, exitCode);
        Assert.Empty(output);
        Assert.Contains("already exists", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_member_and_pair_device_issue_codes_for_members()
    {
        var database = await postgres.CreateDatabaseAsync();

        var added = await RunAsync(database, "add-member", "Luis");
        var paired = await RunAsync(database, "pair-device", "Luis");

        Assert.Equal(AdminCli.Success, added.ExitCode);
        Assert.Equal(AdminCli.Success, paired.ExitCode);
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(database));
        var member = await db.Members.SingleAsync(Ct);
        Assert.Equal(MemberRole.Member, member.Role);
        Assert.Equal(2, await db.PairingCodes.CountAsync(p => p.MemberId == member.Id, Ct));
    }

    [Fact]
    public async Task Pairing_a_device_for_an_unknown_member_is_refused()
    {
        var (exitCode, _, error) = await RunAsync(await postgres.CreateDatabaseAsync(), "pair-device", "Nobody");

        Assert.Equal(AdminCli.Refused, exitCode);
        Assert.Contains("No member", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_role_makes_a_member_an_admin_and_never_removes_the_last_one()
    {
        var database = await postgres.CreateDatabaseAsync();
        await RunAsync(database, "bootstrap-admin", "Ana");
        await RunAsync(database, "add-member", "Luis");

        var promoted = await RunAsync(database, "set-role", "Luis", "admin");
        var demoted = await RunAsync(database, "set-role", "Luis", "member");
        var last = await RunAsync(database, "set-role", "Ana", "member");
        var already = await RunAsync(database, "set-role", "Ana", "admin");

        Assert.Equal((AdminCli.Success, "Luis is now an admin."), (promoted.ExitCode, promoted.Output.Trim()));
        Assert.Equal((AdminCli.Success, "Luis is now an ordinary member."), (demoted.ExitCode, demoted.Output.Trim()));
        Assert.Equal((AdminCli.Success, "Ana is already an admin."), (already.ExitCode, already.Output.Trim()));
        Assert.Equal(AdminCli.Refused, last.ExitCode);
        Assert.Contains("only admin", last.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("set-role", "Ana")]
    [InlineData("set-role", "Ana", "owner")]
    [InlineData("bootstrap-admin")]
    [InlineData("delete-everything", "Ana")]
    [InlineData("add-member", "Ana", "extra")]
    [InlineData("migrate", "now")]
    [InlineData("import")]
    [InlineData("import", "--by")]
    [InlineData("import", "Ana")]
    [InlineData("import", "--by", "Ana", "--now")]
    [InlineData("import", "--dry-run", "--by", "Ana")]
    [InlineData("import-wealth")]
    [InlineData("import-wealth", "Ana", "--by")]
    [InlineData("import-wealth", "--by", "Ana", "--now")]
    [InlineData("import-wealth", "--dry-run", "--by", "Ana")]
    public async Task Wrong_usage_prints_help(params string[] args)
    {
        var (exitCode, output, error) = await RunAsync(postgres.ConnectionString, args);

        Assert.Equal(AdminCli.UsageError, exitCode);
        Assert.Empty(output);
        Assert.Contains("Usage:", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arguments_are_required()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        await Assert.ThrowsAsync<ArgumentNullException>(() => AdminCli.RunAsync([], null!, Stream.Null, TextWriter.Null, TextWriter.Null, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => AdminCli.RunAsync([], services, null!, TextWriter.Null, TextWriter.Null, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => AdminCli.RunAsync([], services, Stream.Null, null!, TextWriter.Null, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => AdminCli.RunAsync([], services, Stream.Null, TextWriter.Null, null!, Ct));
    }

    private static Task<(int ExitCode, string Output, string Error)> RunAsync(string connectionString, params string[] args) =>
        AdminRun.RunAsync(connectionString, input: string.Empty, args);
}
