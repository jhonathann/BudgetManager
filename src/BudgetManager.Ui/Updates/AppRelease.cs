namespace BudgetManager.Ui.Updates;

/// <summary>A newer version of the app than the one installed, published as a GitHub release (D33), and its APK.</summary>
public sealed record AppRelease(Version Version, Uri Apk);
