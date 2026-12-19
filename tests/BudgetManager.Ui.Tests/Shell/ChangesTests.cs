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

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, 0)] // a value to correct
    [InlineData(HttpStatusCode.Conflict, 1)]   // a clash: the list behind it may be out of date
    public async Task A_refusal_about_a_field_goes_to_the_form_when_it_asks(HttpStatusCode status, int reloads)
    {
        var texts = Texts with { Fields = new Dictionary<(HttpStatusCode, string), string> { [(status, "name")] = "Nombre." } };
        Refusal? atField = null;

        await NewChanges().SendAsync(() => Task.FromResult(new ApiResult(status, "name")), texts, atField: r => atField = r);

        Assert.Equal("Nombre.", atField!.Message);
        Assert.Equal(reloads, _reloads);
        Assert.Empty(Services.GetRequiredService<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task A_refusal_about_no_field_is_a_message_even_when_a_form_asks()
    {
        Refusal? atField = null;

        await NewChanges().SendAsync(() => Task.FromResult(new ApiResult(HttpStatusCode.Forbidden)), Texts, atField: r => atField = r);

        Assert.Null(atField);
        Assert.Single(Services.GetRequiredService<ISnackbar>().ShownSnackbars);
    }

    [Fact]
    public async Task A_change_is_required() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => NewChanges().SendAsync<ApiResult>(null!, Texts));

    [Fact]
    public async Task A_refusal_is_required() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => NewChanges().ShowRefusalAsync(null!));
}
