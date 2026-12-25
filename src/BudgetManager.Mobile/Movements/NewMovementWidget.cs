using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Widget;

namespace BudgetManager.Mobile.Movements;

/// <summary>
/// The home-screen widget (#126): a round + button that opens Teddy on «Nuevo movimiento». A widget can't hold the
/// form's fields (Android draws it outside the app), so it only opens the app, as the icon's shortcut does
/// (<see cref="MainActivity.NewMovement"/>). Nothing on it changes, so it is drawn once, when placed.
/// </summary>
// Its name fixed (not .NET's own, which follows the namespace): a widget placed on a home screen keeps finding it. Not
// exported: its updates come from Android itself, which reaches it anyway; other apps don't.
[BroadcastReceiver(Name = "com.jhonathann.budget.NewMovementWidget", Label = "@string/new_movement", Exported = false)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/new_movement_widget")]
[ExcludeFromCodeCoverage(Justification = "Android's widget plumbing: tried on the phone (docs/development.md); what the request does is NewMovementLaunch's, tested in BudgetManager.Ui.Tests.")]
public sealed class NewMovementWidget : AppWidgetProvider
{
    /// <summary>The widget's layout and its button, by their names in the app's resources.</summary>
    public const string Layout = "new_movement_widget";

    public const string Button = "new_movement_widget_button";

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        ArgumentNullException.ThrowIfNull(context);
        var tap = PendingIntent.GetActivity(context, 0, MainActivity.NewMovementIntent(context), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        // By name, not through the Resource class the build generates: the formatting check runs before any build, when it
        // doesn't exist yet. The names are the layout's (Resources/layout/new_movement_widget.xml; ShellTests checks them).
        var resources = context.Resources!;
        var views = new RemoteViews(context.PackageName, resources.GetIdentifier(Layout, "layout", context.PackageName));
        views.SetOnClickPendingIntent(resources.GetIdentifier(Button, "id", context.PackageName), tap);
        appWidgetManager?.UpdateAppWidget(appWidgetIds, views);
    }
}
