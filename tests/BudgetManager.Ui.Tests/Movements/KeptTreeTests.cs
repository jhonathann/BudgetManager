using System.Text.Json;
using BudgetManager.Contracts;
using BudgetManager.Contracts.Categories;
using BudgetManager.Domain.Categories;
using BudgetManager.Ui.Auth;
using BudgetManager.Ui.Movements;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>
/// The category tree kept on the device for the offline form (D6, #110 part 3b): kept without the opening balances,
/// through the session (never while signing out or signed out), and read back only when this app wrote it whole.
/// </summary>
public sealed class KeptTreeTests : UiTestContext
{
    private static readonly RubroResponse Plaza = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "Plaza", null);
    private static readonly ConceptResponse Mercado = new(Plaza.ConceptId, Guid.CreateVersion7(), "Mercado", null, [Plaza]);
    private static readonly CategoryResponse Comida = new(Mercado.CategoryId, "Comida", 250_000m, null, [Mercado], "#F49AC1", CategoryKind.Spending);

    private KeptTree Kept => new(Session);

    [Fact]
    public async Task It_keeps_the_tree_without_the_opening_balances_and_reads_it_back()
    {
        await Session.StartAsync();

        await Kept.KeepAsync([Comida]);

        var tree = Assert.Single((await Kept.RecallAsync())!);
        Assert.Equal(Comida with { OpeningBalance = 0m, Concepts = tree.Concepts }, tree); // an amount the form doesn't need stays off the device
        Assert.Equal(Plaza, tree.Concepts.Single().Rubros.Single());
    }

    [Fact]
    public async Task Nothing_is_kept_while_signed_out()
    {
        SignIn.SetResult(new AuthResult(401, Refused: true));
        await Session.StartAsync();

        await Kept.KeepAsync([Comida]);

        Assert.Empty(Memory.Texts);
    }

    [Fact]
    public async Task Nothing_is_kept_while_signing_out()
    {
        await Session.StartAsync();
        var signOut = Auth.Setup<int>("signOut", _ => true); // no answer yet
        var signingOut = Session.SignOutAsync();
        while (signOut.Invocations.Count == 0)
        {
            await Task.Delay(10, Xunit.TestContext.Current.CancellationToken);
        }

        await Kept.KeepAsync([Comida]); // a load that answered after the sign-out began

        Assert.Empty(Memory.Texts);
        signOut.SetResult(204);
        await signingOut;
    }

    // A whole tree's text, changed by one replacement.
    private static string Changed(string from, string to)
    {
        var text = JsonSerializer.Serialize(new[] { Comida with { OpeningBalance = 0m } }, ContractJson.Options);
        Assert.Contains(from, text, StringComparison.Ordinal);
        return text.Replace(from, to, StringComparison.Ordinal);
    }

    public static TheoryData<string> NotWhole() =>
    [
        "{not json",
        "{}", // not a list
        "[{}]",
        "[null]",
        Changed("\"color\":\"#F49AC1\",", ""), // a field left out
        Changed("\"color\":\"#F49AC1\"", "\"color\":null"),
        Changed("\"name\":\"Comida\"", "\"name\":\" \""),
        Changed($"\"id\":\"{Comida.Id}\"", "\"id\":\"00000000-0000-0000-0000-000000000000\""),
        Changed($"\"rubros\":[", "\"rubros\":null,\"x\":["),
        Changed($"\"concepts\":[", "\"concepts\":[null,"),
        Changed($"\"rubros\":[", "\"rubros\":[null,"),
        Changed("\"name\":\"Mercado\"", "\"name\":\"\""),
        Changed($"\"id\":\"{Mercado.Id}\"", "\"id\":\"00000000-0000-0000-0000-000000000000\""),
        Changed("\"name\":\"Plaza\"", "\"name\":\"\""),
        Changed($"\"id\":\"{Plaza.Id}\"", "\"id\":\"00000000-0000-0000-0000-000000000000\""),
        Changed($"\"id\":\"{Plaza.Id}\"", $"\"id\":\"{Comida.Id}\""), // an id twice: the form looks rubros up by id
        Changed("\"name\":\"Plaza\"", "\"name\":\"Pla\uD800za\""), // a lone surrogate: not text JSON can be read from
    ];

    [Theory]
    [MemberData(nameof(NotWhole))]
    public async Task A_tree_this_app_didnt_write_whole_is_none(string kept)
    {
        Memory.Texts[KeptTree.TreeMemory] = kept;

        Assert.Null(await Kept.RecallAsync());
    }

    [Fact]
    public async Task With_nothing_kept_there_is_none() => Assert.Null(await Kept.RecallAsync());

    [Theory]
    [InlineData(DeviceSession.MemberMemory)] // who signed in is the session's own
    [InlineData(" ")]
    public async Task The_session_keeps_for_a_screen_under_any_name_but_its_own(string name)
    {
        await Session.StartAsync();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Session.RememberAsync(name, "{}"));
    }
}
