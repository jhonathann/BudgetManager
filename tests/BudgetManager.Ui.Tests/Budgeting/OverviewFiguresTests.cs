using BudgetManager.Domain.Budgeting;
using BudgetManager.Ui.Budgeting;

namespace BudgetManager.Ui.Tests.Budgeting;

/// <summary>Inicio's figures on their own (OverviewPageTests covers how they show).</summary>
public class OverviewFiguresTests
{
    [Fact]
    public void A_status_inicio_does_not_know_is_refused_not_shown_as_another()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OverviewFigures.StatusText((CategoryStatus)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => OverviewFigures.StatusClass((CategoryStatus)99));
    }

    [Theory]
    [InlineData(CategoryStatus.Idle, "Sin gastos", "status-idle")]
    [InlineData(CategoryStatus.OnTrack, "En curso", "status-on-track")]
    [InlineData(CategoryStatus.NearLimit, "Casi al límite", "status-near-limit")]
    [InlineData(CategoryStatus.Over, "Excedido", "status-over")]
    [InlineData(CategoryStatus.GoalMet, "Meta cumplida", "status-goal-met")]
    public void Each_status_has_its_text_and_colour(CategoryStatus status, string text, string cssClass)
    {
        Assert.Equal(text, OverviewFigures.StatusText(status));
        Assert.Equal(cssClass, OverviewFigures.StatusClass(status));
    }
}
