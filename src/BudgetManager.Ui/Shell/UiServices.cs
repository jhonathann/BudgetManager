using BudgetManager.Ui.Auth;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace BudgetManager.Ui.Shell;

public static class UiServices
{
    /// <summary>
    /// What the shared screens need from any app that hosts them (the web app, later the Android app), given the
    /// API's address. (auth.js, the browser's sign-in, always talks to its own origin: the web app is served by
    /// the API, D28.)
    /// </summary>
    public static IServiceCollection AddBudgetUi(this IServiceCollection services, Uri apiBaseAddress)
    {
        services.AddMudServices();
        services.AddScoped(_ => new HttpClient { BaseAddress = apiBaseAddress });
        services.AddScoped<DeviceSession>();
        services.AddScoped<ApiClient>();
        return services;
    }
}
