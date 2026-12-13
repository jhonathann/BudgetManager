using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace BudgetManager.Ui.Shell;

public static class UiServices
{
    /// <summary>What the shared screens need from any app that hosts them (the web app, later the Android app).</summary>
    public static IServiceCollection AddBudgetUi(this IServiceCollection services) => services.AddMudServices();
}
