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
    /// <summary>
    /// Opens Teddy asking for «Nuevo movimiento»: in its own task, which the app already open takes (it is single-top,
    /// so it gets the request in <c>OnNewIntent</c>) without restarting.
    /// </summary>
    public static Intent OpenNewMovement(Context context) =>
        new Intent(context, typeof(MainActivity)).SetAction(MainActivity.NewMovement).AddFlags(ActivityFlags.NewTask);

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds)
    {
        ArgumentNullException.ThrowIfNull(context);
        var tap = PendingIntent.GetActivity(context, 0, OpenNewMovement(context), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        var views = new RemoteViews(context.PackageName, Resource.Layout.new_movement_widget);
        views.SetOnClickPendingIntent(Resource.Id.new_movement_widget_button, tap);
        appWidgetManager?.UpdateAppWidget(appWidgetIds, views);
    }
}
