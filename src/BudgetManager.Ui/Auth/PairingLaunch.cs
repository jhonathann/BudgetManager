using BudgetManager.Ui.Shell;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// A pairing link opened from outside the screens (#122: the phone's camera scans Familia's QR and Android opens it in
/// Teddy). Its code is kept until a screen takes it: «Vincular este dispositivo» fills it in (the person still taps
/// «Vincular»), and a device already signed in says so (PairingFromOutside).
/// </summary>
/// <param name="site">The site the links are on: any other address is left.</param>
public sealed class PairingLaunch(SiteAddress site) : OutsideRequest<string>
{
    /// <summary>Asks for the code the link carries; an address that isn't a pairing link with a code asks nothing.</summary>
    public void Open(string? link)
    {
        if (link is not null && PairingLink.CodeIn(site.Value.ToString(), link) is { } code)
        {
            Put(code);
        }
    }

    /// <summary>The code of the last link opened since it was last taken, if any; taken either way.</summary>
    public string? Take() => TakePending();
}
