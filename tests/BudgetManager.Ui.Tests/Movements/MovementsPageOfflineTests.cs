using System.Net;
using BudgetManager.Contracts.Categories;
using BudgetManager.Contracts.Movements;
using BudgetManager.Domain.Movements;
using BudgetManager.Ui.Movements;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using BudgetManager.Ui.Tests.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace BudgetManager.Ui.Tests.Movements;

/// <summary>Movimientos offline (D6, #110): a new movement kept on the device, shown until sent, corrected or discarded.</summary>
public partial class MovementsPageTests
{
    private const string Kept = "Sin conexión: el movimiento quedó guardado en este dispositivo y se enviará cuando vuelva la conexión.";

    private MemoryOutboxStore KeepsAnOutbox()
    {
        var store = new MemoryOutboxStore();
        Services.AddSingleton<IOutboxStore>(store);
        return store;
    }

    private MovementOutbox Outbox => Services.GetRequiredService<MovementOutbox>();

    private static MovementRequest Request(RubroResponse rubro, DateOnly day, decimal amount, string? merchant = null, string? note = null) =>
        new(Guid.CreateVersion7(), rubro.Id, day, amount, merchant, note);

    private static MovementResponse SavedAs(MovementRequest r) =>
        new(r.Id!.Value, r.RubroId!.Value, r.OccurredOn!.Value, r.Amount!.Value, r.Merchant, r.Note, MovementSource.Manual, AnaId, Now, null);

    private static List<string> Rows(IRenderedComponent<Routes> page, string css) => [.. page.FindAll($".{css} .movement-rubro").Select(e => e.TextContent)];

    [Fact]
    public void A_new_movement_without_signal_is_kept_on_the_device_shown_unsent_and_not_counted()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        page.WaitForAssertion(() => Assert.Contains(Kept, page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Movimiento agregado.", page.Markup, StringComparison.Ordinal);
        page.WaitForAssertion(() => Assert.Equal(["Tinto"], Rows(page, "queued")));
        Assert.Equal(["Tinto", "Supermercado", "Almuerzos"], page.FindAll(".day-group")[0].QuerySelectorAll(".movement-rubro").Select(e => e.TextContent)); // on its day, first
        Assert.Equal("Sin enviar", page.Find(".queued .queued-tag").TextContent);
        Assert.Equal("$ 3.000", Spaces(page.Find(".queued .movement-amount").TextContent));
        Assert.Equal("$ 123.000", Spaces(page.Find(".total").TextContent)); // not counted yet
        Assert.Equal("$ 18.000", Spaces(page.Find(".day-total").TextContent));
        Assert.Empty(page.FindAll(".queued .correct-queued")); // waiting: only discarding
        Assert.Equal(Tinto.Id, Assert.Single(Outbox.Queue).Request.RubroId);
    }

    [Fact]
    public void Once_sent_it_is_counted_and_the_month_reloads()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        DialogButton(page, "Agregar");
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued")));
        var request = Outbox.Queue[0].Request;
        var asked = MonthsAsked().Count;
        Api.Answer("api/movements", SavedAs(request), "POST", HttpStatusCode.Created);
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, SavedAs(request)], []));

        Outbox.ConnectionBack();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".queued")));
        page.WaitForAssertion(() => Assert.Equal("$ 126.000", Spaces(page.Find(".total").TextContent)));
        Assert.True(MonthsAsked().Count > asked); // reloaded
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task One_kept_on_another_day_shows_on_it_alone_without_a_total_and_not_in_other_months()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 10), 3_000m), AnaId, Now);
        await Outbox.QueueAsync(Request(Tinto, new(2026, 11, 30), 4_000m), AnaId, Now);
        Api.Unreachable("api/movements", "POST");

        var page = Open();

        var day = page.FindAll(".day-group").Single(g => g.QuerySelector(".day-heading")!.TextContent == "Jueves 10 de diciembre");
        Assert.Null(day.QuerySelector(".day-total")); // nothing counted on it yet
        Assert.Equal(["$ 3.000"], page.FindAll(".queued .movement-amount").Select(e => Spaces(e.TextContent))); // not November's
        Arrow(page, "Mes anterior");
        page.WaitForAssertion(() => Assert.Equal(["$ 4.000"], page.FindAll(".queued .movement-amount").Select(e => Spaces(e.TextContent))));
        Assert.Empty(page.FindAll(".empty")); // a month with only one kept isn't "empty"
    }

    [Fact]
    public async Task A_filter_or_a_search_applies_to_the_kept_ones_too()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 13), 3_000m, "Juan Valdez", "Con Luis"), AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        Assert.Equal("Con Luis", page.Find(".queued .movement-note").TextContent);

        page.FindAll(".movement-chips .chip").Single(c => c.TextContent == "Comida").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".queued")));
        page.FindAll(".movement-chips .chip").Single(c => c.TextContent == "Todas").Click();
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued")));
        page.Find(".movement-search input").Input("valdez");

        page.WaitForAssertion(() => Assert.Equal(["Tinto"], page.FindAll(".movement-rubro").Select(e => e.TextContent)));
    }

    [Fact]
    public async Task A_refused_one_says_why_and_corrected_it_is_sent_with_its_id_and_goes()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.RefuseAsync(request.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");
        var page = Open();
        Assert.Equal("No se pudo guardar", page.Find(".queued .refused-tag").TextContent);
        Assert.Equal("Ese rubro se archivó mientras tanto: elige otro.", page.Find(".queued .movement-problem").TextContent);
        Api.Answer("api/movements", SavedAs(request with { RubroId = Energia.Id }), "POST", HttpStatusCode.Created);

        page.Find(".queued .correct-queued").Click();
        page.WaitForAssertion(() => Assert.Equal("60.000", Input(page, "movement-amount")));
        PickRubro(page, "energ", "Energía");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        var sent = Api.Body<MovementRequest>(Assert.Single(Api.To("api/movements", "POST")));
        Assert.Equal(request.Id, sent.Id); // its own id
        Assert.Equal(Energia.Id, sent.RubroId);
        page.WaitForAssertion(() => Assert.Empty(Outbox.Queue));
    }

    [Fact]
    public async Task Corrected_without_signal_it_is_kept_again_corrected()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.RefuseAsync(request.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");
        Api.Unreachable("api/movements", "POST");
        var page = Open();

        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");
        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(Kept, page.Markup, StringComparison.Ordinal));
        var kept = Assert.Single(Outbox.Queue);
        Assert.True(kept.Waiting);
        Assert.Equal(Energia.Id, kept.Request.RubroId);
    }

    [Fact]
    public async Task Corrected_and_saved_but_not_taken_out_of_the_device_it_says_so()
    {
        var store = KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.RefuseAsync(request.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");
        Api.Answer("api/movements", SavedAs(request), "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");
        store.WriteFails = true;

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("Se guardó, pero sigue en la lista de este dispositivo: descártalo.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Discarding_one_takes_it_out_and_deshacer_keeps_it_again()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var page = Open();

        page.Find(".queued .discard-queued").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".queued")));
        Assert.Contains("Movimiento descartado: Tinto", Spaces(page.Markup), StringComparison.Ordinal);
        Assert.Empty(Outbox.Queue);
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued")));
        Assert.Equal(request, Assert.Single(Outbox.Queue).Request);
    }

    [Fact]
    public async Task A_discard_the_device_cant_keep_says_so_and_keeps_it()
    {
        var store = KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 13), 3_000m), AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        store.WriteFails = true;

        page.Find(".queued .discard-queued").Click();

        page.WaitForAssertion(() => Assert.Contains("No se pudo descartar el movimiento. Inténtalo de nuevo.", page.Markup, StringComparison.Ordinal));
        Assert.Single(page.FindAll(".queued"));
    }

    [Fact]
    public async Task The_kept_ones_are_sent_once_signed_in()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        Api.Answer("api/movements", SavedAs(request), "POST", HttpStatusCode.Created);

        var page = Open();

        page.WaitForAssertion(() => Assert.Empty(Outbox.Queue));
        Assert.Equal(request.Id, Api.Body<MovementRequest>(Assert.Single(Api.To("api/movements", "POST"))).Id);
    }

    [Fact]
    public void A_server_error_isnt_kept_the_form_offers_to_try_again()
    {
        KeepsAnOutbox();
        Api.Respond("api/movements", HttpStatusCode.InternalServerError, "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo agregar el movimiento. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        Assert.Empty(Outbox.Queue); // the server answered: it may be saved, and the form retries it with its id
    }

    [Fact]
    public void Without_signal_and_a_device_that_cant_keep_it_the_form_offers_to_try_again()
    {
        var store = KeepsAnOutbox();
        store.WriteFails = true;
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Contains("No se pudo agregar el movimiento. Inténtalo de nuevo.", page.Find(".mud-dialog .general-error").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain(Kept, page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_correction_refused_again_says_why_in_the_form_and_stays_kept()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.RefuseAsync(request.Id!.Value, "Ese rubro se archivó mientras tanto: elige otro.");
        Api.Raw("api/movements", HttpStatusCode.BadRequest, FakeApi.Problem("amount"), "POST");
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(MovementLabels.AmountRule, page.Find(".mud-dialog .movement-amount").TextContent, StringComparison.Ordinal));
        Assert.Single(Outbox.Queue);
    }
}
