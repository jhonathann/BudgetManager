using System.Net;
using BudgetManager.Ui.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>
/// The month screens' shared rules (#91, MonthScreen): one month for the app, kept in the address. Checked on a bare month
/// screen; each real screen has a test that it opens on its address's month. Today is 13 December 2026 (UTC).
/// </summary>
public class MonthScreenTests : UiTestContext
{
    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private ShownMonth Shared => Services.GetRequiredService<ShownMonth>();

    [Fact]
    public void A_screen_opens_on_the_current_month_and_puts_it_in_the_address()
    {
        Navigation.NavigateTo("/mes");

        var screen = Render<TestMonthScreen>();

        Assert.Equal([new DateOnly(2026, 12, 1)], screen.Instance.Asked);
        Assert.EndsWith("/mes?mes=2026-12", Navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-11", "2026-11")]
    [InlineData("2027-12", "2027-12")] // a year ahead: entries may be there
    [InlineData("2028-01", "2026-12")] // more than a year ahead: none can be
    [InlineData("2000-01", "2000-01")]
    [InlineData("1999-12", "2026-12")] // before 2000
    [InlineData("noviembre", "2026-12")]
    [InlineData("2026-13", "2026-12")]
    public void An_address_opens_on_its_month_when_entries_may_be_in_it_and_is_set_right_otherwise(string asked, string shown)
    {
        Navigation.NavigateTo($"/mes?mes={asked}");

        var screen = Render<TestMonthScreen>();

        Assert.Equal([Months(shown)], screen.Instance.Asked);
        Assert.EndsWith($"/mes?mes={shown}", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_month_in_the_address_loads_it_and_the_same_one_does_not()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();

        Navigation.NavigateTo("/mes?mes=2026-10"); // a link, or the browser's back
        Navigation.NavigateTo("/mes?mes=2026-10");

        screen.WaitForAssertion(() => Assert.Equal([Months("2026-12"), Months("2026-10")], screen.Instance.Asked));
    }

    [Fact]
    public void The_arrows_move_from_the_month_asked_for_and_the_address_follows()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();

        screen.InvokeAsync(() => screen.Instance.GoAsync(-1));
        screen.InvokeAsync(() => screen.Instance.GoAsync(-1));

        screen.WaitForAssertion(() => Assert.Equal([Months("2026-12"), Months("2026-11"), Months("2026-10")], screen.Instance.Asked));
        Assert.EndsWith("/mes?mes=2026-10", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void The_screen_s_own_link_without_a_month_gets_it_back_without_loading_again()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();
        screen.InvokeAsync(() => screen.Instance.GoAsync(-1));
        screen.WaitForAssertion(() => Assert.EndsWith("/mes?mes=2026-11", Navigation.Uri, StringComparison.Ordinal));

        Navigation.NavigateTo("/mes"); // its link in the sidebar

        screen.WaitForAssertion(() => Assert.EndsWith("/mes?mes=2026-11", Navigation.Uri, StringComparison.Ordinal));
        Assert.Equal(2, screen.Instance.Asked.Count);
    }

    [Fact]
    public async Task Another_screen_opens_on_the_month_picked_on_one()
    {
        Navigation.NavigateTo("/mes");
        var first = Render<TestMonthScreen>();
        await first.InvokeAsync(() => first.Instance.GoAsync(-1));
        await DisposeComponentsAsync();

        Navigation.NavigateTo("/otro"); // its link has no month
        var second = Render<TestMonthScreen>();

        Assert.Equal([Months("2026-11")], second.Instance.Asked);
    }

    [Fact]
    public void Until_a_month_is_picked_the_screens_follow_the_date_into_a_new_month()
    {
        Navigation.NavigateTo("/mes");
        Render<TestMonthScreen>();

        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)); // the app left open past midnight

        Assert.Equal(Months("2027-01"), Shared.Wanted);
    }

    [Fact]
    public void A_month_picked_stays_until_the_current_month_is_picked_again()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();
        screen.InvokeAsync(() => screen.Instance.GoAsync(-1)); // November
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 10, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(Months("2026-11"), Shared.Wanted);

        screen.InvokeAsync(() => screen.Instance.GoToAsync(new DateOnly(2027, 1, 5))); // back on the current month
        Clock.SetUtcNow(new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Equal(Months("2027-02"), Shared.Wanted); // following the date again
    }

    [Fact]
    public void A_failed_load_on_view_goes_back_to_the_month_shown()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>(p => p.Add(s => s.Failing, Months("2026-11")));

        screen.InvokeAsync(() => screen.Instance.GoAsync(-1));

        screen.WaitForAssertion(() => Assert.Equal(Months("2026-12"), Shared.Wanted));
        Assert.EndsWith("/mes?mes=2026-12", Navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_load_that_ends_after_the_screen_was_left_changes_neither_the_month_nor_the_next_address(bool fails)
    {
        var november = new TaskCompletionSource<ApiResult<TestMonthScreen.Shown>>();
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>(p => p.Add(s => s.Held, (Months("2026-11"), november.Task)));
        var going = screen.InvokeAsync(() => screen.Instance.GoAsync(-1)); // November, slow: still loading when the screen is left

        await DisposeComponentsAsync(); // left for another screen
        Navigation.NavigateTo("/categorias");
        november.SetResult(fails
            ? new ApiResult<TestMonthScreen.Shown>(HttpStatusCode.InternalServerError, null)
            : new ApiResult<TestMonthScreen.Shown>(HttpStatusCode.OK, new(Months("2026-11"))));
        await going; // the load has ended, and what follows it has run

        Assert.Equal(Months("2026-11"), Shared.Wanted);
        Assert.EndsWith("/categorias", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void A_screen_left_open_past_the_month_catches_up_when_its_link_is_tapped()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));

        Navigation.NavigateTo("/mes"); // its link (or coming back to it)

        screen.WaitForAssertion(() => Assert.Equal([Months("2026-12"), Months("2027-01")], screen.Instance.Asked));
        Assert.EndsWith("/mes?mes=2027-01", Navigation.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, "2026-11")]
    [InlineData(+1, "2027-01")] // not February: from the month shown
    public void While_behind_the_arrows_move_from_the_month_shown(int months, string asked)
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>();
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero)); // still showing December

        screen.InvokeAsync(() => screen.Instance.GoAsync(months));

        screen.WaitForAssertion(() => Assert.Equal(Months(asked), screen.Instance.Asked[^1]));
    }

    [Fact]
    public void Following_the_date_a_failed_reload_never_pins_the_old_month()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>(p => p.Add(s => s.Failing, Months("2027-01")));
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero));

        screen.InvokeAsync(() => screen.Instance.ReloadAsync()); // the app back to the front, offline: January fails

        screen.WaitForAssertion(() => Assert.Equal([Months("2026-12"), Months("2027-01")], screen.Instance.Asked)); // once
        Assert.EndsWith("/mes?mes=2027-01", Navigation.Uri, StringComparison.Ordinal); // its own write: no second try
        Assert.True(Shared.Following);
        Clock.SetUtcNow(new DateTimeOffset(2027, 2, 3, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(Months("2027-02"), Shared.Wanted);
    }

    [Fact]
    public async Task A_left_screen_s_arrows_and_saves_change_nothing()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>().Instance;
        await DisposeComponentsAsync(); // a dialog of it may still be open (a phone's back gesture)

        await screen.GoAsync(-1);
        await screen.GoToAsync(new DateOnly(2026, 10, 5));
        screen.Pick(new DateOnly(2026, 9, 1)); // Presupuesto's edit, closed after leaving

        Assert.True(Shared.Following);
        Assert.Equal([Months("2026-12")], screen.Asked);
    }

    [Fact]
    public async Task An_older_load_of_the_month_ending_first_leaves_the_arrows_counting_from_the_newest()
    {
        Navigation.NavigateTo("/mes");
        TaskCompletionSource<ApiResult<TestMonthScreen.Shown>> opening = new(), older = new(), newest = new();
        var screen = Render<TestMonthScreen>(p => p.Add(s => s.HeldEach, (Months("2026-12"), new Queue<TaskCompletionSource<ApiResult<TestMonthScreen.Shown>>>([opening, older, newest]))));
        await screen.InvokeAsync(() => opening.SetResult(new(HttpStatusCode.OK, new(Months("2026-12")))));
        await screen.InvokeAsync(() => screen.Instance.GoAsync(-2)); // October, shown
        _ = screen.InvokeAsync(() => screen.Instance.GoToAsync(Months("2026-12"))); // December again: held
        await screen.InvokeAsync(() => screen.Instance.GoAsync(-1)); // November, shown, while it waits
        _ = screen.InvokeAsync(() => screen.Instance.GoToAsync(Months("2026-12"))); // December once more: held

        await screen.InvokeAsync(() => older.SetResult(new(HttpStatusCode.OK, new(Months("2026-12"))))); // the older one ends first

        Assert.Equal(Months("2026-12"), screen.Instance.ArrowsFrom); // the newest still loading: the arrows count from December
        await screen.InvokeAsync(() => newest.SetResult(new(HttpStatusCode.OK, new(Months("2026-12")))));
    }

    [Fact]
    public async Task A_catch_up_that_fails_counts_the_arrows_from_the_month_shown_again()
    {
        Navigation.NavigateTo("/mes");
        var screen = Render<TestMonthScreen>(p => p.Add(s => s.Failing, Months("2027-01")));
        Clock.SetUtcNow(new DateTimeOffset(2027, 1, 2, 15, 0, 0, TimeSpan.Zero)); // left open into January

        await screen.InvokeAsync(() => screen.Instance.ReloadAsync()); // the catch-up fails: December still shown

        Assert.Equal(Months("2026-12"), screen.Instance.ArrowsFrom);
    }

    private static DateOnly Months(string month) => BudgetManager.Contracts.Budgeting.Months.Parse(month)!.Value;

    /// <summary>A bare month screen: it loads a made-up answer for each month asked for, and says which month it shows.</summary>
    private sealed class TestMonthScreen : MonthScreen
    {
        private Loads<Shown> _loads = null!;

        public sealed record Shown(DateOnly Month);

        [Inject]
        private ISnackbar Snackbar { get; set; } = null!;

        /// <summary>A month whose load fails.</summary>
        [Parameter]
        public DateOnly? Failing { get; set; }

        /// <summary>A month whose load waits for this answer.</summary>
        [Parameter]
        public (DateOnly Month, Task<ApiResult<Shown>> Answer)? Held { get; set; }

        public List<DateOnly> Asked { get; } = [];

        /// <summary>A month whose loads each wait for the next of these answers.</summary>
        [Parameter]
        public (DateOnly Month, Queue<TaskCompletionSource<ApiResult<Shown>>> Answers)? HeldEach { get; set; }

        public new DateOnly ArrowsFrom => base.ArrowsFrom;

        public new Task GoAsync(int months) => base.GoAsync(months);

        public new Task GoToAsync(DateOnly date) => base.GoToAsync(date);

        public new Task ReloadAsync() => base.ReloadAsync();

        public new void Pick(DateOnly date) => base.Pick(date);

        protected override void OnInitialized() => _loads = new Loads<Shown>(Snackbar);

        protected override Task LoadMonthAsync() => LoadAsync(_loads, Answer, shown => shown.Month);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.AddContent(1, _loads.Value?.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture));
            builder.CloseElement();
        }

        private Task<ApiResult<Shown>> Answer(DateOnly month)
        {
            Asked.Add(month);
            if (Held is { } held && held.Month == month)
            {
                return held.Answer;
            }

            if (HeldEach is { } each && each.Month == month)
            {
                return each.Answers.Dequeue().Task;
            }

            return Task.FromResult(month == Failing
                ? new ApiResult<Shown>(HttpStatusCode.InternalServerError, null)
                : new ApiResult<Shown>(HttpStatusCode.OK, new Shown(month)));
        }
    }
}
