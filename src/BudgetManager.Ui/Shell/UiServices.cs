using BudgetManager.Ui.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MudBlazor.Services;

namespace BudgetManager.Ui.Shell;

public static class UiServices
{
    /// <summary>
    /// What the shared screens need from any app that hosts them (the web app, later the Android app). The host
    /// also registers an HttpClient whose base address is the API's.
    /// </summary>
    public static IServiceCollection AddBudgetUi(this IServiceCollection services)
    {
        services.AddMudServices();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DeviceSession>();
        return services;
    }
}
