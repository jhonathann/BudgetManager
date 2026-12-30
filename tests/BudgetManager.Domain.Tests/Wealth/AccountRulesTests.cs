using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Refusals;
using BudgetManager.Domain.Wealth;

namespace BudgetManager.Domain.Tests.Wealth;

public class AccountRulesTests
{
    [Theory]
    [InlineData(AccountKind.Investment, true)]
    [InlineData(AccountKind.Savings, true)]
    [InlineData(AccountKind.Bank, true)]
    [InlineData(AccountKind.Debt, false)]
    [InlineData(AccountKind.CreditCard, false)]
    public void Only_what_the_family_has_can_be_followed_or_get_a_fixed_contribution(AccountKind kind, bool held)
    {
        Assert.Equal(held, AccountRules.IsHeld(kind));
    }

    [Fact]
    public void An_account_is_archived_only_once_its_latest_value_is_0_or_with_no_record()
    {
        Assert.True(AccountRules.CanArchive([]));
        Assert.True(AccountRules.CanArchive([Record(1, 0m, 1_000m), Record(2, 1_050m, -1_050m)])); // all taken out
        Assert.False(AccountRules.CanArchive([Record(2, 0m, 0m), Record(1, 1_000m, 0m), Record(3, 5m, 0m)])); // the latest by date holds money
        Assert.False(AccountRules.CanArchive([Record(1, 0m, 0m), Record(2, 0m, 0.01m)])); // a cent is still something
    }

    [Theory]
    [InlineData(" Fondora ", "Fondora")]
    [InlineData("   ", null)] // empty: none
    [InlineData("", null)]
    [InlineData(null, null)]
    public void An_institution_is_a_trimmed_name_or_none(string? typed, string? kept)
    {
        Assert.Equal(kept, AccountRules.Institution(typed, "institution"));
    }

    [Fact]
    public void An_institution_follows_the_naming_rule()
    {
        var refusal = Assert.Throws<InvalidValueException>(() => AccountRules.Institution(new string('x', Names.MaxLength + 1), "institution"));

        Assert.Equal(("institution", "A name for an institution needs 1 to 100 characters, none of them hidden (control or zero-width characters)."), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData(true, AccountKind.Investment, true)]
    [InlineData(false, AccountKind.Investment, false)]
    [InlineData(false, AccountKind.Debt, false)] // not following a debt is fine
    public void A_return_is_followed_as_asked_for_an_account_the_family_has(bool followed, AccountKind kind, bool kept)
    {
        Assert.Equal(kept, AccountRules.FollowsReturn(followed, kind, "followsReturn"));
    }

    [Theory]
    [InlineData(AccountKind.Debt)]
    [InlineData(AccountKind.CreditCard)]
    public void What_is_owed_is_never_followed(AccountKind kind)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => AccountRules.FollowsReturn(true, kind, "followsReturn"));

        Assert.Equal(("followsReturn", "Only an account the family has can have its return followed, not a debt or a card."), (refusal.Field, refusal.Message));
    }

    [Fact]
    public void A_fixed_contribution_is_none_or_more_than_0_for_an_account_the_family_has()
    {
        Assert.Null(AccountRules.FixedContribution(null, AccountKind.Debt, "fixed"));
        Assert.Equal(0.01m, AccountRules.FixedContribution(0.01m, AccountKind.Savings, "fixed"));
        Assert.Equal(700_000m, AccountRules.FixedContribution(700_000m, AccountKind.Bank, "fixed"));
    }

    [Theory]
    [InlineData("0", AccountKind.Savings, "A fixed monthly contribution is more than 0 (or none).")]
    [InlineData("-0.01", AccountKind.Savings, "A fixed monthly contribution is more than 0 (or none).")]
    [InlineData("0.001", AccountKind.Savings, "An amount has at most 2 decimals and 12 digits before them.")]
    [InlineData("500", AccountKind.Debt, "Only an account the family has can have a fixed monthly contribution, not a debt or a card.")]
    [InlineData("500", AccountKind.CreditCard, "Only an account the family has can have a fixed monthly contribution, not a debt or a card.")]
    public void A_fixed_contribution_breaking_a_rule_is_refused(string amount, AccountKind kind, string message)
    {
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        var refusal = Assert.Throws<InvalidValueException>(() => AccountRules.FixedContribution(value, kind, "fixed"));

        Assert.Equal(("fixed", message), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1500.25")]
    public void A_value_is_0_or_more(string value)
    {
        Assert.Equal(Amount(value), AccountRules.ValueBefore(Amount(value), "valueBefore"));
    }

    [Theory]
    [InlineData("-0.01", "A value is 0 or more (for a debt or a card, what is owed).")]
    [InlineData("0.001", "An amount has at most 2 decimals and 12 digits before them.")]
    public void A_value_below_0_or_with_3_decimals_is_refused(string value, string message)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => AccountRules.ValueBefore(Amount(value), "valueBefore"));

        Assert.Equal(("valueBefore", message), (refusal.Field, refusal.Message));
    }

    [Theory]
    [InlineData("500", "0", true)]   // put in
    [InlineData("-100", "100", true)] // everything taken out
    [InlineData("0", "100", false)]  // not followed: just the value
    public void A_contribution_is_kept_when_it_follows_the_rules(string contribution, string valueBefore, bool followed)
    {
        Assert.Equal(Amount(contribution), AccountRules.Contribution(Amount(contribution), Amount(valueBefore), followed, "contribution"));
    }

    [Theory]
    [InlineData("50", "100", false, "Only an account whose return is followed has contributions: note just its value.")]
    [InlineData("-0.01", "100", false, "Only an account whose return is followed has contributions: note just its value.")]
    [InlineData("-100.01", "100", true, "No more can be taken out than there was.")]
    [InlineData("0.001", "100", true, "An amount has at most 2 decimals and 12 digits before them.")]
    public void A_contribution_breaking_a_rule_is_refused(string contribution, string valueBefore, bool followed, string message)
    {
        var refusal = Assert.Throws<InvalidValueException>(() => AccountRules.Contribution(Amount(contribution), Amount(valueBefore), followed, "contribution"));

        Assert.Equal(("contribution", message), (refusal.Field, refusal.Message));
    }

    [Fact]
    public void An_account_no_longer_followed_may_keep_the_contribution_stored_but_no_other()
    {
        Assert.Equal(500m, AccountRules.Contribution(500m, 1_000m, followed: false, "contribution", stored: 500m));
        Assert.Throws<InvalidValueException>(() => AccountRules.Contribution(400m, 1_000m, followed: false, "contribution", stored: 500m));
        Assert.Throws<InvalidValueException>(() => AccountRules.Contribution(500m, 1_000m, followed: false, "contribution"));
    }

    private static decimal Amount(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static AccountRecord Record(int month, decimal valueBefore, decimal contribution) => new(new DateOnly(2026, month, 1), valueBefore, contribution);

    [Theory]
    [InlineData(0, false, null, true)]
    [InlineData(100, true, null, true)]
    [InlineData(100, false, null, false)]
    [InlineData(100, false, 100, true)]   // the one kept from when it was followed
    [InlineData(-100, false, 100, false)]
    public void A_contribution_is_one_the_account_may_have(int contribution, bool followed, int? stored, bool may)
    {
        Assert.Equal(may, AccountRules.MayContribute(contribution, followed, stored));
    }

    [Theory]
    [InlineData(100, -100, true)]
    [InlineData(100, -101, false)]
    [InlineData(0, 50, true)]
    public void A_withdrawal_takes_out_no_more_than_there_was(int valueBefore, int contribution, bool fits)
    {
        Assert.Equal(fits, AccountRules.TakesOutNoMore(valueBefore, contribution));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)] // its return not followed
    [InlineData(true, true, false)]   // archived
    [InlineData(false, true, false)]
    public void A_rubro_can_be_linked_to_an_active_followed_account_only(bool followed, bool archived, bool may)
    {
        Assert.Equal(may, AccountRules.MayBeFed(followed, archived));
    }
}
