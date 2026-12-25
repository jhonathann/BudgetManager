using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.OS;

namespace BudgetManager.Mobile.Movements;

/// <summary>
/// The icon shortcut's relay (#126, what Android calls a trampoline): Android opens a shortcut by clearing the task it starts in, which would
/// restart Teddy's screens (and lose what was on them). So the shortcut opens this, invisible, in a task of its own,
/// and it hands «Nuevo movimiento» to Teddy as the widget does (the app already open takes it), then closes.
/// </summary>
// Its name fixed: the shortcut names it (Resources/xml/shortcuts.xml). Not exported: the launcher opens a shortcut as
// the app itself.
[Activity(Name = ActivityName, Theme = "@android:style/Theme.NoDisplay", Exported = false, TaskAffinity = "",
    ExcludeFromRecents = true, NoHistory = true)]
[ExcludeFromCodeCoverage(Justification = "Android's plumbing: tried on the phone (docs/development.md); what the request does is NewMovementLaunch's, tested in BudgetManager.Ui.Tests.")]
public sealed class NewMovementRelayActivity : Activity
{
    /// <summary>The activity's name on the phone.</summary>
    public const string ActivityName = "com.jhonathann.budget.NewMovementRelayActivity";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        StartActivity(MainActivity.NewMovementIntent(this));
        Finish();
    }
}
