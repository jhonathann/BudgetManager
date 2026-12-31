using QRCoder;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// A pairing code as a link and a QR image. The new phone scans it with its own camera app, which opens the
/// link (in Teddy when it is installed, #122, else in the browser): the app then fills in the code, and the person still taps "Vincular" (a link never pairs by itself).
/// The code goes after the #, which browsers never send to the server, so it stays out of its logs.
/// </summary>
public static class PairingLink
{
    public const string Path = "pair";

    /// <summary>The route of the page a pairing link opens on a device already signed in.</summary>
    public const string Route = "/" + Path;

    /// <summary>The link for a code, on the app's own address (e.g. https://budget.jhonathann.com/pair#K7QM-2XPF).</summary>
    public static string For(string appBaseUri, string code) => $"{appBaseUri}{Path}#{Uri.EscapeDataString(code)}";

    /// <summary>The code a pairing link carries, or null if the address isn't one.</summary>
    public static string? CodeIn(string appBaseUri, string uri)
    {
        var prefix = $"{appBaseUri}{Path}#";
        return uri.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && uri.Length > prefix.Length
            ? Uri.UnescapeDataString(uri[prefix.Length..])
            : null;
    }

    /// <summary>The link as a QR code, a PNG data URL for an img (the security policy allows data: images).</summary>
    public static string QrImage(string link)
    {
        using var data = QRCodeGenerator.GenerateQrCode(link, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        return $"data:image/png;base64,{Convert.ToBase64String(png)}";
    }
}
