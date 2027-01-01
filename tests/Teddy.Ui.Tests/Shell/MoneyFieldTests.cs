using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Teddy.Ui.Shell;

namespace Teddy.Ui.Tests.Shell;

/// <summary>#91: an amount field tidies what is typed, and money.js shows it with the caret where it was.</summary>
// Amounts are made up (D12).
public class MoneyFieldTests : UiTestContext
{
    private decimal? _value;

    private IRenderedComponent<MoneyField> Field(decimal? start = null, bool withSign = false) =>
        Render<MoneyField>(p => p
            .Add(f => f.Label, "Valor")
            .Add(f => f.HelperText, "Ayuda")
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

        // The second left the text as it was: the script is told, as the field won't say when it is typed again.
        var shown = Money.Invocations.Where(i => i.Identifier.StartsWith("show", StringComparison.Ordinal)).Select(i => (i.Identifier, (string?)i.Arguments[1])).ToList();
        Assert.Equal([("show", "1.234"), ("showUnchanged", "1.234")], shown);
        Assert.Equal("1.234a", Money.Invocations.Last(i => i.Identifier == "showUnchanged").Arguments[2]);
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

    [Fact]
    public void A_sum_shows_its_result_and_is_worth_it_all_along()
    {
        var field = Field();

        field.Find("input").Input("45000+12500*2");

        Assert.Equal("45.000 + 12.500 × 2", field.Find("input").GetAttribute("value"));
        Assert.Equal("= $\u00A070.000", Helper(field));
        Assert.Equal(70_000m, _value);
    }

    [Fact]
    public void Leaving_the_field_puts_the_result_in_the_sums_place_and_hides_the_operators_a_moment_later()
    {
        var field = Field();
        field.Find(".money-calculator").Click();
        field.Find("input").Input("45000+12500");

        field.Find(".money-field-box").TriggerEvent("onfocusout", new FocusEventArgs());
        Assert.Equal("45.000 + 12.500", field.Find("input").GetAttribute("value")); // nothing moves under the tap that left it
        Assert.Single(field.FindAll(".money-operators"));
        Clock.Advance(MoneyField.SettleTime);

        field.WaitForAssertion(() => Assert.Equal("57.500", field.Find("input").GetAttribute("value")));
        Assert.Equal("57.500", Money.Invocations.Last(i => i.Identifier == "show").Arguments[1]);
        Assert.Equal("Ayuda", Helper(field));
        Assert.Empty(field.FindAll(".money-operators"));
        Assert.Equal(57_500m, _value);
    }

    [Fact]
    public void Leaving_an_amount_alone_hides_the_operators_and_keeps_its_centavos()
    {
        var field = Field(1250.5m);
        field.Find(".money-calculator").Click();

        field.Find(".money-field-box").TriggerEvent("onfocusout", new FocusEventArgs());
        Clock.Advance(MoneyField.SettleTime);

        field.WaitForAssertion(() => Assert.Empty(field.FindAll(".money-operators")));
        Assert.Equal("1.250,5", field.Find("input").GetAttribute("value"));
    }

    [Fact]
    public async Task Leaving_a_field_with_nothing_to_settle_asks_the_script_nothing()
    {
        var field = Field(1250m);

        var left = field.Find(".money-field-box").TriggerEventAsync("onfocusout", new FocusEventArgs());
        Clock.Advance(MoneyField.SettleTime);
        await left;

        Assert.DoesNotContain(Money.Invocations, i => i.Identifier == "isActive");
    }

    [Fact]
    public async Task A_field_left_and_come_back_to_keeps_its_sum()
    {
        var field = Field();
        field.Find("input").Input("5+3");

        var left = field.Find(".money-field-box").TriggerEventAsync("onfocusout", new FocusEventArgs());
        await field.Find(".money-field-box").TriggerEventAsync("onfocusin", new FocusEventArgs()); // as a tap on the «−» does
        Clock.Advance(MoneyField.SettleTime);
        await left;

        Assert.Equal("5 + 3", field.Find("input").GetAttribute("value"));
    }

    [Fact]
    public async Task A_sum_stays_when_the_whole_app_is_left()
    {
        Money.Setup<bool>("isActive", _ => true).SetResult(true); // the field still is where typing goes
        var field = Field();
        field.Find(".money-calculator").Click();
        field.Find("input").Input("45000+");

        var left = field.Find(".money-field-box").TriggerEventAsync("onfocusout", new FocusEventArgs());
        Clock.Advance(MoneyField.SettleTime);
        await left;

        Assert.Equal("45.000 +", field.Find("input").GetAttribute("value"));
        Assert.Single(field.FindAll(".money-operators"));
    }

    [Fact]
    public async Task A_field_gone_while_it_waits_asks_the_script_nothing()
    {
        var field = Field();
        field.Find("input").Input("5+3");
        var left = field.Find(".money-field-box").TriggerEventAsync("onfocusout", new FocusEventArgs());

        await DisposeComponentsAsync();
        Clock.Advance(MoneyField.SettleTime);
        await left;

        Assert.DoesNotContain(Money.Invocations, i => i.Identifier == "isActive");
    }

    [Theory]
    [InlineData("3-5", "3 − 5", "-2")]                     // below 0, in a field without a sign
    [InlineData("9999999999999*9", "9.999.999.999.999 × 9", "89999999999991")] // more digits than an amount shows
    public void A_result_the_field_cant_show_leaves_the_sum(string typed, string shown, string value)
    {
        var field = Field();
        field.Find("input").Input(typed);
        field.Find(".money-calculator").Click();

        field.Find(".money-field-box").TriggerEvent("onfocusout", new FocusEventArgs());
        Clock.Advance(MoneyField.SettleTime);

        field.WaitForAssertion(() => Assert.Empty(field.FindAll(".money-operators")));
        Assert.Equal(shown, field.Find("input").GetAttribute("value"));
        Assert.Equal(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), _value);
    }

    [Fact]
    public void The_calculator_shows_the_operators_and_hides_them_with_the_focus_in_the_field()
    {
        var field = Field(5000m);
        Assert.Empty(field.FindAll(".money-operators"));
        Assert.Equal(("Hacer cuentas", "false"), (field.Find(".money-calculator").GetAttribute("aria-label"), field.Find(".money-calculator").GetAttribute("aria-expanded")));

        field.Find(".money-calculator").Click();
        Assert.Equal(["+", "−", "×", "÷"], field.FindAll(".money-operators button").Select(b => b.TextContent));
        Assert.Equal(["Más", "Menos", "Por", "Entre"], field.FindAll(".money-operators button").Select(b => b.GetAttribute("aria-label")));
        Assert.Equal("true", field.Find(".money-calculator").GetAttribute("aria-expanded"));
        Assert.Single(Money.Invocations, i => i.Identifier == "keepFocus"); // the caret stays where it was

        field.Find(".money-calculator").Click();
        Assert.Empty(field.FindAll(".money-operators"));
    }

    [Fact]
    public void An_operator_is_typed_by_the_script_at_the_caret()
    {
        var field = Field(5000m);
        field.Find(".money-calculator").Click();

        field.FindAll(".money-operators button")[2].Click();

        Assert.Equal("×", Assert.Single(Money.Invocations, i => i.Identifier == "insert").Arguments[1]);
    }

    [Fact]
    public void Without_the_script_an_operator_goes_at_the_end()
    {
        Money.SetupVoid("track", _ => true).SetException(new JSException("blocked"));
        var field = Field(5000m);
        field.Find(".money-calculator").Click();

        field.FindAll(".money-operators button")[0].Click();

        Assert.Equal("5.000 +", field.Find("input").GetAttribute("value"));
    }

    [Fact]
    public void The_minus_button_flips_a_sums_result()
    {
        var field = Field(withSign: true);
        field.Find("input").Input("3-5");
        Assert.Equal("true", field.Find(".money-sign").GetAttribute("aria-pressed")); // -2

        field.Find(".money-sign").Click();

        Assert.Equal(("2", 2m), (field.Find("input").GetAttribute("value"), _value));
        Assert.Equal("2", Money.Invocations.Last(i => i.Identifier == "focusEnd").Arguments[1]);
    }

    [Fact]
    public void The_minus_button_leaves_a_sum_too_large_to_show_as_it_is()
    {
        var field = Field(withSign: true);
        field.Find("input").Input("5-9999999999999*9");

        field.Find(".money-sign").Click();

        Assert.Equal("5 − 9.999.999.999.999 × 9", field.Find("input").GetAttribute("value"));
    }

    [Fact]
    public void A_digit_typed_in_front_of_the_minus_leaves_the_amount_negative()
    {
        var field = Field(-20_000m, withSign: true);

        field.Find("input").Input("1-20.000");

        Assert.Equal(("-120.000", -120_000m), (field.Find("input").GetAttribute("value"), _value));
    }

    private static string Helper(IRenderedComponent<MoneyField> field) => field.Find(".mud-input-helper-text").TextContent.Trim();
}
