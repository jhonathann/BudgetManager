using System.Net;
using BudgetManager.Ui.Shell;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29: one change at a time, reloaded after, a refusal explained.</summary>
public class ChangesTests : UiTestContext
{
    private static readonly ChangeTexts Texts = new("No se pudo.", "Ya no puedes.", new Dictionary<(HttpStatusCode, string), string>());

    private int _reloads;
    private int _renders;

    private Changes NewChanges() => new(Services.GetRequiredService<ISnackbar>(), () => { _reloads++; return Task.CompletedTask; }, () => _renders++);

    [Fact]
    public async Task A_change_that_worked_reloads_and_shows_it_was_busy()
    {
        var changes = NewChanges();
        var busyWhileSending = false;

        var result = await changes.SendAsync(() => { busyWhileSending = changes.Busy; return Task.FromResult(new ApiResult<string>(HttpStatusCode.Created, "nuevo")); }, Texts);

        Assert.Equal("nuevo", result!.Value); // what it answered, for the caller to use
        Assert.True(busyWhileSending);
        Assert.False(changes.Busy);
        Assert.Equal((1, 1), (_reloads, _renders));
    }

    [Fact]
    public async Task A_second_change_while_one_is_sent_is_ignored()
    {
        var changes = NewChanges();
        var held = new TaskCompletionSource<ApiResult>();
        var sent = 0;

        var first = changes.SendAsync(() => { sent++; return held.Task; }, Texts);
        Assert.Null(await changes.SendAsync(() => { sent++; return held.Task; }, Texts)); // skipped
        held.SetResult(new ApiResult(HttpStatusCode.NoContent));
        await first;

        Assert.Equal(1, sent);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, 1)] // changed meanwhile: reload
    [InlineData(HttpStatusCode.InternalServerError, 0)]
    public async Task A_refused_change_is_explained_and_reloads_only_when_the_data_changed(HttpStatusCode status, int reloads)
    {
        var snackbar = Services.GetRequiredService<ISnackbar>();

        await NewChanges().SendAsync(() => Task.FromResult(new ApiResult(status)), Texts);

        Assert.Equal(reloads, _reloads);
        Assert.Single(snackbar.ShownSnackbars);
    }

    [Fact]
    public async Task A_change_is_required() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => NewChanges().SendAsync<ApiResult>(null!, Texts));

    [Fact]
    public async Task A_refusal_is_required() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => NewChanges().ShowRefusalAsync(null!));
}
