namespace BudgetManager.Ui.Shell;

/// <summary>
/// The site's public address (#108): the web app's own, which the API serves (D28), so links the screens hand out
/// (a pairing QR) open there from any device. In the Android app the page runs at the WebView's internal address, so
/// a link built from the page's own address would open nothing.
/// </summary>
public sealed record SiteAddress(Uri Value);
