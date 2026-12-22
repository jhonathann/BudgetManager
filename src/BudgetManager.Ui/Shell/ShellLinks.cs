using MudBlazor;

namespace BudgetManager.Ui.Shell;

/// <summary>A screen the shell links to: where it is, its name and its icon, and whether only admins see it.</summary>
public sealed record ShellLink(string Href, string Text, string Icon, bool AdminOnly = false)
{
    /// <summary>Whether <paramref name="path"/> (relative to the app, without query) is this screen or one under it.</summary>
    public bool IsAt(string path) =>
        Href.Length == 0 ? path.Length == 0 : path == Href || path.StartsWith(Href + "/", StringComparison.Ordinal);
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
    public static readonly ShellLink Categories = new("categories", "Categorías", Icons.Material.Outlined.GridView);
    public static readonly ShellLink Devices = new("devices", "Mis dispositivos", Icons.Material.Outlined.Devices);
    public static readonly ShellLink Family = new("members", "Familia", Icons.Material.Outlined.People, AdminOnly: true);

    /// <summary>Every screen, for the sidebar.</summary>
    public static IReadOnlyList<ShellLink> All { get; } = [Home, Movements, Income, Budget, Categories, Devices, Family];

    /// <summary>The screens behind "Más" on a phone (the tabs hold the rest).</summary>
    public static IReadOnlyList<ShellLink> More { get; } = [Income, Categories, Devices, Family];

    /// <summary>What a member sees of <paramref name="links"/>: admins see every one.</summary>
    public static IEnumerable<ShellLink> For(this IEnumerable<ShellLink> links, bool isAdmin) =>
        links.Where(l => isAdmin || !l.AdminOnly);
}
