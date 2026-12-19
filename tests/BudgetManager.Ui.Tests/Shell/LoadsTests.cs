using System.Net;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29's load rules: the newest answer wins; a failed first load offers to retry; a failed reload keeps what was shown.</summary>
public class LoadsTests : UiTestContext
{
    private ISnackbar Snackbar => Services.GetRequiredService<ISnackbar>();

    [Fact]
    public async Task An_answer_is_shown_and_a_failed_first_load_offers_to_retry()
    {
        var loads = new Loads<string>(Snackbar);

        Assert.False(await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(HttpStatusCode.InternalServerError, null))));
        Assert.True(loads.Failed);
        Assert.True(await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(HttpStatusCode.OK, "árbol"))));

        Assert.Equal(("árbol", false), (loads.Value, loads.Failed));
        Assert.Empty(Snackbar.ShownSnackbars); // nothing was shown yet: the screen itself offered to retry
    }

    [Fact]
    public async Task Retrying_after_a_failed_first_load_shows_it_is_loading_again()
    {
        var loads = new Loads<string>(Snackbar);
        await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(HttpStatusCode.InternalServerError, null)));
        var retry = new TaskCompletionSource<ApiResult<string>>();

        var pending = loads.LoadAsync(() => retry.Task);

        Assert.False(loads.Failed); // the spinner, not "Reintentar", while it loads
        retry.SetResult(new ApiResult<string>(HttpStatusCode.OK, "árbol"));
        await pending;
    }

    [Fact]
    public async Task A_failed_reload_keeps_what_was_shown_and_says_so()
    {
        var loads = new Loads<string>(Snackbar);
        await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(HttpStatusCode.OK, "árbol")));

        Assert.False(await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(null, null))));

        Assert.Equal(("árbol", false), (loads.Value, loads.Failed));
        Assert.Single(Snackbar.ShownSnackbars);
    }

    [Fact]
    public async Task A_late_older_answer_cant_undo_a_newer_one()
    {
        var loads = new Loads<string>(Snackbar);
        var older = new TaskCompletionSource<ApiResult<string>>();

        var first = loads.LoadAsync(() => older.Task);
        await loads.LoadAsync(() => Task.FromResult(new ApiResult<string>(HttpStatusCode.OK, "nuevo")));
        older.SetResult(new ApiResult<string>(HttpStatusCode.OK, "viejo"));

        Assert.True(await first); // overtaken: left to the newer load
        Assert.Equal("nuevo", loads.Value);
    }

    [Fact]
    public async Task A_load_is_required() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => new Loads<string>(Snackbar).LoadAsync(null!));
}
