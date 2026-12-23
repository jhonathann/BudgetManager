using BudgetManager.Ui.Shell;
using Microsoft.JSInterop;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>#91: an amount field tidies what is typed, and money.js shows it with the caret where it was.</summary>
// Amounts are made up (D12).
public class MoneyFieldTests : UiTestContext
{
    private decimal? _value;

    private IRenderedComponent<MoneyField> Field(decimal? start = null, bool withSign = false) =>
        Render<MoneyField>(p => p
            .Add(f => f.Label, "Valor")
            .Add(f => f.Value, start)
            .Add(f => f.WithSign, withSign)
            .Add(f => f.ValueChanged, v => _value = v));

    [Fact]
    public void The_script_watches_the_field_and_shows_what_was_typed_tidy_even_when_it_reads_as_before()
    {
        var field = Field();
        Assert.Single(Money.Invocations, i => i.Identifier == "track");

        field.Find("input").Input("1234");
        field.Find("input").Input("1.234a"); // a letter: the text stays "1.234", but the field must drop the "a"

        var shown = Money.Invocations.Where(i => i.Identifier == "show").Select(i => (string?)i.Arguments[1]).ToList();
        Assert.Equal(["1.234", "1.234"], shown);
        Assert.Equal(1234m, _value);
    }

    [Fact]
    public void A_value_set_from_outside_is_not_sent_to_the_script()
    {
        var field = Field(1000m);

        field.Render(p => p.Add(f => f.Value, 2500m));

        Assert.Equal("2.500", field.Find("input").GetAttribute("value"));
        Assert.DoesNotContain(Money.Invocations, i => i.Identifier == "show");
    }

    [Fact]
    public void Without_the_script_the_field_still_tidies_what_is_typed()
    {
        Money.SetupVoid("track", _ => true).SetException(new JSException("blocked"));
        var field = Field();

        field.Find("input").Input("1250000");

        Assert.Equal("1.250.000", field.Find("input").GetAttribute("value"));
        Assert.Equal(1250000m, _value);
        Assert.DoesNotContain(Money.Invocations, i => i.Identifier == "show");
    }

    [Fact]
    public void A_field_without_a_sign_has_no_minus_button_and_drops_a_typed_minus()
    {
        var field = Field();

        field.Find("input").Input("-1250");

        Assert.Empty(field.FindAll(".money-sign"));
        Assert.Equal(1250m, _value);
    }

    [Fact]
    public void The_minus_button_flips_a_signed_amount_and_says_whether_it_is_on()
    {
        var field = Field(1250m, withSign: true);
        Assert.Equal("false", field.Find(".money-sign").GetAttribute("aria-pressed"));

        field.Find(".money-sign").Click();
        Assert.Equal(-1250m, _value);
        Assert.Equal("-1.250", field.Find("input").GetAttribute("value"));
        Assert.Equal("true", field.Find(".money-sign").GetAttribute("aria-pressed"));
        // The script puts the focus back in the field, the caret after the new text, so typing goes on from there.
        Assert.Equal(["-1.250"], Money.Invocations.Where(i => i.Identifier == "focusEnd").Select(i => (string?)i.Arguments[1]));

        field.Find(".money-sign").Click();
        Assert.Equal(1250m, _value);
        Assert.Equal("false", field.Find(".money-sign").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void The_minus_button_on_an_empty_field_waits_for_the_digits()
    {
        var field = Field(withSign: true);

        field.Find(".money-sign").Click();
        Assert.Equal("-", field.Find("input").GetAttribute("value"));
        Assert.Null(_value);
        Assert.Equal("true", field.Find(".money-sign").GetAttribute("aria-pressed"));

        field.Find(".money-sign").Click();
        Assert.Equal("", field.Find("input").GetAttribute("value"));
        Assert.Null(_value);
    }
}
