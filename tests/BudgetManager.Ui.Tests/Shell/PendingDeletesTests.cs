using System.Diagnostics;
using System.Net;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>#91: deleting without asking: hidden at once, «Deshacer» for a while, then sent, one after the other.</summary>
public class PendingDeletesTests : UiTestContext
{
    private static readonly ChangeTexts Texts = new("No se pudo eliminar.", "No puedes.", new Dictionary<(HttpStatusCode, string), string>());

    private int _reloads;
    private int _renders;

    private ISnackbar Snackbar => Services.GetRequiredService<ISnackbar>();

    private PendingDeletes New() => new(Snackbar, Clock, () => { _reloads++; return Task.CompletedTask; }, () => _renders++);

    [Fact]
    public async Task A_delete_hides_the_entry_at_once_and_is_sent_only_once_deshacer_has_gone()
    {
        var deletes = New();
        var (id, sent, answer) = (Guid.CreateVersion7(), 0, new TaskCompletionSource<ApiResult>());

        var deleting = deletes.DeleteAsync(id, "Eliminado.", () => { sent++; return answer.Task; }, Texts);

        Assert.True(deletes.Hides(id));
        Assert.Equal("Eliminado.", Assert.Single(Snackbar.ShownSnackbars).Message);
        Clock.Advance(PendingDeletes.UndoTime - TimeSpan.FromMilliseconds(1));
        Assert.Equal(0, sent);
        Clock.Advance(TimeSpan.FromMilliseconds(1));
        await UntilAsync(() => sent == 1);
        Assert.True(deletes.Busy); // being sent
        Assert.Empty(Snackbar.ShownSnackbars); // it can't be undone any more
        answer.SetResult(new ApiResult(HttpStatusCode.NoContent));
        await deleting;

        Assert.False(deletes.Hides(id));
        Assert.False(deletes.Busy);
        Assert.Equal(1, _reloads);
    }

    [Fact]
    public async Task Leaving_within_deshacer_keeps_the_entry_sends_nothing_and_redraws_nothing()
    {
        var deletes = New();
        var (id, sent) = (Guid.CreateVersion7(), 0);
        var deleting = deletes.DeleteAsync(id, "Eliminado.", () => { sent++; return Task.FromResult(new ApiResult(HttpStatusCode.NoContent)); }, Texts);

        deletes.Dispose();
        Assert.Empty(Snackbar.ShownSnackbars); // at once, as the screen closes
        await deleting;
        Clock.Advance(PendingDeletes.UndoTime);

        Assert.Equal((0, 0), (sent, _renders)); // the screen is gone
        Assert.False(deletes.Hides(id));
        Assert.Empty(Snackbar.ShownSnackbars);
    }

    [Fact]
    public async Task Deletes_whose_time_ends_together_are_sent_one_after_the_other()
    {
        var deletes = New();
        var first = new TaskCompletionSource<ApiResult>();
        var order = new List<string>();
        var a = deletes.DeleteAsync(Guid.CreateVersion7(), "A.", () => { order.Add("A"); return first.Task; }, Texts);
        var b = deletes.DeleteAsync(Guid.CreateVersion7(), "B.", () => { order.Add("B"); return Task.FromResult(new ApiResult(HttpStatusCode.NoContent)); }, Texts);
        Assert.Equal(2, Snackbar.ShownSnackbars.Count()); // each its own «Deshacer», though alike

        Clock.Advance(PendingDeletes.UndoTime);
        await UntilAsync(() => order.Count == 1);
        Assert.Equal(["A"], order); // B waits its turn
        first.SetResult(new ApiResult(HttpStatusCode.InternalServerError)); // even when A fails
        await Task.WhenAll(a, b);

        Assert.Equal(["A", "B"], order);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, false)] // already gone: deleted all the same
    [InlineData(HttpStatusCode.InternalServerError, true)]
    public async Task An_entry_already_gone_counts_as_deleted_and_a_failure_says_so(HttpStatusCode status, bool says)
    {
        var deletes = New();
        var deleting = deletes.DeleteAsync(Guid.CreateVersion7(), "Eliminado.", () => Task.FromResult(new ApiResult(status)), Texts);

        Clock.Advance(PendingDeletes.UndoTime);
        await deleting;

        Assert.Equal(says, Snackbar.ShownSnackbars.Any(s => s.Message == "No se pudo eliminar. Inténtalo de nuevo."));
    }

    // What the clock let run, runs on another thread here (no screen): wait for it, a while at most.
    private static async Task UntilAsync(Func<bool> done)
    {
        for (var wait = Stopwatch.StartNew(); !done() && wait.Elapsed < TimeSpan.FromSeconds(10);)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        Assert.True(done());
    }
}
