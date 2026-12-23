using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>#91: the day picked in a tap (two quick days), or «Otra fecha», which opens a date field.</summary>
public class DayChoiceTests : UiTestContext
{
    private static readonly DateOnly Today = new(2026, 12, 13);
    private static readonly QuickDay[] Quick = [new("Hoy", Today), new("Ayer", Today.AddDays(-1))];

    private DateOnly? _value;

    private IRenderedComponent<DayChoice> Choice(DateOnly start, string? refused = null)
    {
        _value = start;
        return Render<DayChoice>(p => p
            .Add(d => d.Quick, Quick)
            .Add(d => d.Value, start)
            .Add(d => d.ValueChanged, v => _value = v)
            .Add(d => d.Today, Today)
            .Add(d => d.Refused, refused));
    }

    private static string[] Pressed(IRenderedComponent<DayChoice> choice) =>
        [.. choice.FindAll(".chip").Select(c => c.GetAttribute("aria-pressed")!)];

    [Fact]
    public void A_quick_day_shows_picked_and_another_opens_the_date_field()
    {
        Assert.Equal(["true", "false", "false"], Pressed(Choice(Today)));
        Assert.Empty(Choice(Today).FindAll("input"));

        var other = Choice(new(2026, 11, 30));

        Assert.Equal(["false", "false", "true"], Pressed(other));
        Assert.Equal("30/11/2026", other.Find("input").GetAttribute("value"));
        Assert.Equal("Lunes 30/11/2026", other.Find(".day-choice-shown").TextContent);
    }

    [Fact]
    public void A_tap_picks_the_day_and_closes_the_date_field()
    {
        var choice = Choice(new(2026, 11, 30));

        choice.FindAll(".chip")[1].Click();

        Assert.Equal(Today.AddDays(-1), _value);
        Assert.Empty(choice.FindAll("input"));
    }

    [Fact]
    public void A_day_set_by_the_form_shows_as_if_picked()
    {
        var choice = Choice(new(2026, 11, 30));

        choice.Render(p => p.Add(d => d.Value, Today));

        Assert.Equal(["true", "false", "false"], Pressed(choice));
    }

    [Fact]
    public void A_refusal_opens_the_date_field_once()
    {
        var choice = Choice(Today);

        choice.Render(p => p.Add(d => d.Refused, "Fecha no válida."));
        Assert.Contains("Fecha no válida.", choice.Markup, StringComparison.Ordinal);
        choice.FindAll(".chip")[0].Click(); // a tap closes it again
        choice.Render(p => p.Add(d => d.Value, Today)); // the form redraws, the refusal not cleared yet

        Assert.Empty(choice.FindAll("input"));
    }
}
