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

        Services.GetRequiredService<AppFocus>().OnReturned();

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
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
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
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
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
    public async Task Corrected_and_saved_but_not_taken_out_of_the_device_it_shows_once_and_goes_on_the_next_load()
    {
        var store = KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var corrected = request with { RubroId = Energia.Id };
        Api.Answer("api/movements", SavedAs(corrected), "POST", HttpStatusCode.Created);
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 182_999.5m, [Groceries, GasBill, Lunch, Refund, SavedAs(corrected)], []));
        var removals = store.Writes;

        DialogButton(page, "Guardar");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        store.WriteFails = true; // the device can't take it out now

        page.Find("button[aria-label='Actualizar']").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".queued"))); // shown once, saved
        store.WriteFails = false;
        page.Find("button[aria-label='Actualizar']").Click();
        page.WaitForAssertion(() => Assert.Empty(Outbox.Queue)); // taken out once it can be
        Assert.True(store.Writes > removals);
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
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        Api.Raw("api/movements", HttpStatusCode.BadRequest, FakeApi.Problem("amount"), "POST");
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains(MovementLabels.AmountRule, page.Find(".mud-dialog .movement-amount").TextContent, StringComparison.Ordinal));
        Assert.Single(Outbox.Queue);
    }

    [Fact]
    public async Task One_kept_that_the_month_already_has_as_it_is_shows_once_and_goes()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, SavedAs(request)], []));

        var page = Open();

        page.WaitForAssertion(() => Assert.Empty(Outbox.Queue)); // its answer was lost: it was sent
        Assert.Empty(page.FindAll(".queued"));
        Assert.Single(page.FindAll(".movement-rubro"), e => e.TextContent == "Tinto");
    }

    [Fact]
    public async Task One_kept_that_the_month_has_with_other_values_shows_both_and_says_so_once_sent()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.SavedBefore);
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, SavedAs(request with { Amount = 30_000m })], []));

        var page = Open();

        Assert.Equal(2, page.FindAll(".movement-rubro").Count(e => e.TextContent == "Tinto")); // the saved one, and the one kept
        Assert.Empty(page.FindAll(".queued .correct-queued")); // correcting can't work: only discarding
        Assert.Single(page.FindAll(".queued .discard-queued"));
    }

    [Fact]
    public async Task One_logged_by_someone_else_on_this_device_can_only_be_discarded()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, LuisId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.LoggedByOther);

        var page = Open();

        Assert.Equal("Lo registró otra persona en este dispositivo.", page.Find(".queued .movement-problem").TextContent);
        Assert.Empty(page.FindAll(".queued .correct-queued"));
    }

    [Fact]
    public async Task One_refused_for_someone_else_can_only_be_discarded_too()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, LuisId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));

        var page = Open();

        Assert.Empty(page.FindAll(".queued .correct-queued")); // Ana can't save Luis's as hers
    }

    [Fact]
    public async Task Deshacer_puts_back_a_refused_one_as_it_was()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var page = Open();

        page.Find(".queued .discard-queued").Click();
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued")));
        var back = Assert.Single(Outbox.Queue);
        Assert.Equal("Ese rubro se archivó mientras tanto: elige otro.", back.Problem); // not sent again as if new
        Assert.Empty(Api.To("api/movements", "POST"));
    }

    [Fact]
    public async Task A_deshacer_the_device_cant_keep_says_so()
    {
        var store = KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 13), 3_000m), AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".queued .discard-queued").Click();
        store.WriteFails = true;

        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Contains("No se pudo deshacer: el movimiento ya no está en este dispositivo.", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task One_being_sent_cant_be_discarded_meanwhile()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        var held = Api.Hold("api/movements", "POST");
        Api.Answer("api/movements", SavedAs(request), "POST", HttpStatusCode.Created);

        var page = Navigate(); // signing in starts sending it
        page.WaitForAssertion(() => Assert.Equal(request.Id, Outbox.SendingNow));
        page.WaitForAssertion(() => Assert.True(page.Find(".queued .discard-queued").HasAttribute("disabled")));

        held.SetResult();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".queued")));
    }

    [Fact]
    public void Kept_in_the_month_shown_no_reload_is_tried_and_no_failure_shows()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        var asked = MonthsAsked().Count;
        Api.FailOnce(MonthPath("2026-12"), HttpStatusCode.InternalServerError);
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".mud-dialog")));
        Assert.Equal(asked, MonthsAsked().Count); // offline, a reload could only fail
        Assert.DoesNotContain("No se pudo actualizar", page.Markup, StringComparison.Ordinal);
        Assert.Single(page.FindAll(".queued"));
    }

    [Fact]
    public void Kept_in_another_month_that_month_shows()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        Date(page, "30/11/2026");
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal("Noviembre de 2026", page.Find(".month").TextContent));
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued")));
    }

    [Fact]
    public void A_device_signed_out_during_a_save_keeps_nothing_and_shows_pairing()
    {
        KeepsAnOutbox();
        Api.Respond("api/movements", HttpStatusCode.Unauthorized, "POST");
        var page = Open();
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");
        SignIn.SetResult(new BudgetManager.Ui.Auth.AuthResult(401, "")); // revoked meanwhile

        DialogButton(page, "Agregar");

        page.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", page.Find("h1").TextContent));
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public void Kept_with_agregar_otro_the_next_form_opens_without_reloading_behind()
    {
        KeepsAnOutbox();
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        var asked = MonthsAsked().Count;
        page.Find(".add-movement").Click();
        PickRubro(page, "tinto", "Tinto");
        Amount(page, "3000");

        DialogButton(page, "Agregar otro");

        page.WaitForAssertion(() => Assert.Equal("", Input(page, "movement-rubro") ?? "")); // the next form
        Assert.Equal(asked, MonthsAsked().Count); // behind it, drawn already: no reload that offline could only fail
        Assert.Single(page.FindAll(".queued"));
    }

    [Fact]
    public async Task One_kept_with_spaces_round_its_merchant_is_recognised_once_saved()
    {
        KeepsAnOutbox();
        var typed = Request(Tinto, new(2026, 12, 13), 3_000m, "Juan Valdez ", ""); // a phone keyboard's trailing space
        await Outbox.QueueAsync(typed, AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var saved = SavedAs(typed with { Merchant = "Juan Valdez", Note = null }); // as the server keeps it
        Api.Answer(MonthPath("2026-12"), new MovementMonthResponse(new(2026, 12, 1), 125_999.5m, [Groceries, GasBill, Lunch, Refund, saved], []));

        var page = Open();

        page.WaitForAssertion(() => Assert.Empty(Outbox.Queue));
        Assert.Empty(page.FindAll(".queued"));
    }

    [Fact]
    public async Task Deshacer_after_signing_out_puts_nothing_back()
    {
        KeepsAnOutbox();
        await Outbox.QueueAsync(Request(Tinto, new(2026, 12, 13), 3_000m), AnaId, Now);
        Api.Unreachable("api/movements", "POST");
        var page = Open();
        page.Find(".queued .discard-queued").Click();
        page.WaitForAssertion(() => Assert.Contains("Deshacer", page.Markup, StringComparison.Ordinal));

        await page.InvokeAsync(() => Session.SignedOutElsewhere()); // another tab signed this device out (it cleared it)
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Equal("Vincular este dispositivo", page.Find("h1").TextContent));
        Assert.Empty(Outbox.Queue);
    }

    [Fact]
    public async Task A_correction_saved_after_someone_else_signed_in_is_not_saved_as_theirs()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");
        Api.Answer("api/me", Member with { MemberId = LuisId, DisplayName = "Luis" }); // another tab: Ana signed out, Luis paired
        await page.InvokeAsync(() => Session.SignedOutElsewhere());
        await page.InvokeAsync(() => Session.SignedInElsewhere());

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("No puedes cambiar los movimientos.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(Api.To("api/movements", "POST")); // nothing sent as Luis's
    }

    [Fact]
    public async Task Deshacer_brings_back_a_discarded_movement_someone_else_logged()
    {
        KeepsAnOutbox();
        var request = Request(Tinto, new(2026, 12, 13), 3_000m);
        await Outbox.QueueAsync(request, LuisId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.LoggedByOther);
        var page = Open();

        page.Find(".queued .discard-queued").Click();
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Deshacer").Click());

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".queued"))); // Ana discarded it, Ana puts it back
    }

    [Fact]
    public async Task A_correction_saved_after_the_device_signed_out_sends_nothing()
    {
        KeepsAnOutbox();
        var request = Request(Gas, new(2026, 12, 12), 60_000m);
        await Outbox.QueueAsync(request, AnaId, Now);
        await Outbox.ParkAsync(request.Id!.Value, ParkReason.Refused, new ApiResult(HttpStatusCode.Conflict, "rubroId"));
        var page = Open();
        page.Find(".queued .correct-queued").Click();
        PickRubro(page, "energ", "Energía");
        await page.InvokeAsync(() => Session.SignedOutElsewhere()); // another tab signed out

        DialogButton(page, "Guardar");

        page.WaitForAssertion(() => Assert.Contains("No puedes cambiar los movimientos.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(Api.To("api/movements", "POST"));
    }
}
