using System.Net;
using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Tests.Shell;

/// <summary>D29: what a refused change tells the person, and when the screen reloads.</summary>
public class RefusedTests
{
    private static readonly ChangeTexts Texts = new(
        "No se pudo guardar.", "Ya no puedes.",
        new Dictionary<(HttpStatusCode, string), string>
        {
            [(HttpStatusCode.BadRequest, "name")] = "Nombre inválido.",
            [(HttpStatusCode.Conflict, "name")] = "Nombre tomado.",
        });

    public static TheoryData<HttpStatusCode?, string?, string, bool, string?> Cases => new()
    {
        { HttpStatusCode.BadRequest, "name", "Nombre inválido.", false, "name" },
        { HttpStatusCode.Conflict, "name", "Nombre tomado.", true, "name" },   // a clash: the list behind may be old
        { HttpStatusCode.Conflict, "parentId", Refused.Changed, true, null },  // a field with no text here: about the data
        { HttpStatusCode.Conflict, null, Refused.Changed, true, null },
        { HttpStatusCode.NotFound, null, Refused.Gone, true, null },
        { HttpStatusCode.Forbidden, null, "Ya no puedes.", false, null },
        { HttpStatusCode.BadRequest, "other", "No se pudo guardar. Inténtalo de nuevo.", false, null },
        { HttpStatusCode.InternalServerError, null, "No se pudo guardar. Inténtalo de nuevo.", false, null },
        { null, null, "No se pudo guardar. Inténtalo de nuevo.", false, null }, // no answer
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_refusal_is_explained_by_its_status_and_field(HttpStatusCode? status, string? field, string message, bool reload, string? at) =>
        Assert.Equal(new Refused(message, reload, at), Refused.Explain(new ApiResult(status, field), Texts));

    [Fact]
    public void A_screen_can_say_more_about_a_conflict() =>
        Assert.Equal("Cambia el nombre.", Refused.Explain(new ApiResult(HttpStatusCode.Conflict), Texts with { Conflict = "Cambia el nombre." }).Message);

    [Fact]
    public void Both_the_result_and_the_texts_are_required()
    {
        Assert.Throws<ArgumentNullException>(() => Refused.Explain(null!, Texts));
        Assert.Throws<ArgumentNullException>(() => Refused.Explain(new ApiResult(HttpStatusCode.Conflict), null!));
    }
}
