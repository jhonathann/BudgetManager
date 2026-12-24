namespace BudgetManager.Ui.Shell;

/// <summary>
/// What the app is called where people see it (#108): the sidebar and each screen's tab title (ScreenTitle). Files
/// that can't read it repeat it, and tests compare them with it: the web app's index.html (the title before the app
/// starts) and manifest (the installed app's name), and the Android app's page and project (the name under its icon,
/// D32). The code keeps BudgetManager (#116).
/// </summary>
public static class AppName
{
    public const string Value = "Teddy";
}
