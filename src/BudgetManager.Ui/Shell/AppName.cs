namespace BudgetManager.Ui.Shell;

/// <summary>
/// What the app is called where people see it (#108): the sidebar, each screen's tab title («Inicio · Teddy»), and, in
/// their own files, the installed app's name (the web app's manifest, the Android app). The code keeps BudgetManager
/// (#116).
/// </summary>
public static class AppName
{
    public const string Value = "Teddy";

    /// <summary>A screen's tab title: its name, then the app's.</summary>
    public static string Title(string screen) => $"{screen} · {Value}";
}
