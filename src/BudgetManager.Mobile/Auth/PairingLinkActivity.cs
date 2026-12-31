using System.Diagnostics.CodeAnalysis;
using Android.App;
using Android.Content;
using Android.OS;
using BudgetManager.Ui.Auth;

namespace BudgetManager.Mobile.Auth;

/// <summary>
/// Opens Familia's pairing QR in Teddy (#122, an Android App Link): scanned with the phone's camera, the link comes
/// here instead of the browser. Android gives Teddy the link only once it has checked with the site that this app may
/// open it (<c>/.well-known/assetlinks.json</c>, which names Teddy and its release key; «Teddy dev» isn't there).
/// Invisible, it hands the link to Teddy as the widget does (the app already open takes it), then
/// closes: opened by the camera directly, Teddy could start a second time inside the camera's task; this opens it in its own.
/// </summary>
// Exported, as any app that opens a link must reach it: it takes nothing but the link, which only fills in a code
// (PairingLaunch checks the address; the person still taps «Vincular»).
[Activity(Name = "com.jhonathann.budget.PairingLinkActivity", Theme = "@android:style/Theme.NoDisplay", Exported = true, TaskAffinity = "",
    ExcludeFromRecents = true, NoHistory = true)]
[IntentFilter([Intent.ActionView], AutoVerify = true, Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable],
    DataScheme = "https", DataHost = MauiProgram.Site, DataPath = PairingLink.Route)]
[ExcludeFromCodeCoverage(Justification = "Android's plumbing: tried on the phone (docs/development.md); what the link does is PairingLaunch's, tested in BudgetManager.Ui.Tests.")]
public sealed class PairingLinkActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        StartActivity(MainActivity.PairingIntent(this, Intent?.Data));
        Finish();
    }
}
