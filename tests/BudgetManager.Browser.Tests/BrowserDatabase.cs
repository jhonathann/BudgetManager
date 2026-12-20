namespace BudgetManager.Browser.Tests;

/// <summary>
/// The browser tests' PostgreSQL container (<see cref="PostgresFixture"/>), started only in their own run
/// (<see cref="BrowserFactAttribute"/>): the run of the other tests, which skips them, starts nothing for them.
/// </summary>
public sealed class BrowserDatabase : IAsyncLifetime
{
    private PostgresFixture? _postgres;

    public async ValueTask InitializeAsync()
    {
        if (BrowserFactAttribute.Enabled)
        {
            _postgres = new PostgresFixture(); // it reaches Docker as soon as it's made
            await _postgres.InitializeAsync();
        }
    }

    /// <summary>A new, empty, migrated database (<see cref="PostgresFixture.CreateDatabaseAsync"/>).</summary>
    public Task<string> CreateDatabaseAsync() =>
        (_postgres ?? throw new InvalidOperationException(BrowserFactAttribute.NotStarted)).CreateDatabaseAsync();

    public async ValueTask DisposeAsync()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }
}
