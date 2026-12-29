using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>A screen the shell links to: where it is, its name and its icon, and whether only admins see it.</summary>
public sealed record ShellLink(string Href, string Text, string Icon, bool AdminOnly = false, bool CaptureOnly = false)
{
    /// <summary>Whether <paramref name="path"/> (relative to the app, without query) is this screen or one under it.</summary>
    public bool IsAt(string path) =>
        Href.Length == 0 ? path.Length == 0 : path == Href || path.StartsWith(Href + "/", StringComparison.Ordinal);

    /// <summary>Whether the app is on this screen (or one under it) now.</summary>
    public bool IsCurrent(NavigationManager navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        var path = navigation.ToBaseRelativePath(navigation.Uri);
        var end = path.IndexOfAny(['?', '#']);
        return IsAt((end < 0 ? path : path[..end]).TrimEnd('/'));
    }
}

/// <summary>
/// The screens in the shell (#91), in one order for the sidebar (wide screens), the bottom tabs and "Más" (phones).
/// </summary>
public static class ShellLinks
{
    public static readonly ShellLink Home = new("", "Inicio", Icons.Material.Outlined.Home);
    public static readonly ShellLink Movements = new("movements", "Movimientos", Icons.Material.Outlined.SwapVert);
    public static readonly ShellLink Income = new("income", "Ingresos", Icons.Material.Outlined.Download);
    public static readonly ShellLink Budget = new("budget", "Presupuesto", Icons.Material.Outlined.PieChart);
    public static readonly ShellLink Summary = new("summary", "Resumen", Icons.Material.Outlined.Insights);
    public static readonly ShellLink Wealth = new("wealth", "Patrimonio", Icons.Material.Outlined.AccountBalance);
    public static readonly ShellLink Categories = new("categories", "Categorías", Icons.Material.Outlined.GridView);
    public static readonly ShellLink Devices = new("devices", "Mis dispositivos", Icons.Material.Outlined.Devices);
    public static readonly ShellLink Family = new("members", "Familia", Icons.Material.Outlined.People, AdminOnly: true);
    public static readonly ShellLink Capture = new("capture", "Notificaciones", Icons.Material.Outlined.NotificationsActive, CaptureOnly: true);

    /// <summary>Every screen, for the sidebar.</summary>
    public static IReadOnlyList<ShellLink> All { get; } = [Home, Movements, Income, Budget, Summary, Wealth, Categories, Devices, Capture, Family];

    /// <summary>The screens in the bottom tabs on a phone, in order ("+" goes after the second).</summary>
    public static IReadOnlyList<ShellLink> Tabs { get; } = [Home, Movements, Budget];

    /// <summary>The screens behind "Más" on a phone: every other one, so a new screen is never out of reach there.</summary>
    public static IReadOnlyList<ShellLink> More { get; } = [.. All.Except(Tabs)];

    /// <summary>
    /// What a member sees of <paramref name="links"/>: admins see every one; Notificaciones only where the app can
    /// capture them (the Android app, D7).
    /// </summary>
    public static IEnumerable<ShellLink> For(this IEnumerable<ShellLink> links, bool isAdmin, bool captures) =>
        links.Where(l => (isAdmin || !l.AdminOnly) && (captures || !l.CaptureOnly));
}
