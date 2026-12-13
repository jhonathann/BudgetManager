using System.Globalization;
using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Auth;

/// <summary>How members and devices read on screen, in Spanish (D28).</summary>
public static class Labels
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-CO");

    public static string Role(MemberRole role) => role switch
    {
        MemberRole.Admin => "Administrador",
        _ => "Miembro",
    };

    public static string Platform(DevicePlatform platform) => platform switch
    {
        DevicePlatform.Android => "Android",
        _ => "Navegador",
    };

    /// <summary>Why a device ended (D15).</summary>
    public static string Revocation(RevocationReason reason) => reason switch
    {
        RevocationReason.TokenReuse => "Bloqueado por seguridad: su acceso se usó desde otro lugar",
        RevocationReason.Admin => "Revocado por un administrador",
        RevocationReason.Idle => "Vencido tras 90 días sin uso",
        _ => "Cerró sesión",
    };

    /// <summary>A moment in the given time zone (the browser's), e.g. "13 dic 2026, 10:05 a. m.".</summary>
    public static string When(DateTimeOffset moment, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(moment, zone).ToString("d MMM yyyy, h:mm tt", Spanish);

    /// <summary>A time of day in the given time zone, e.g. "10:15 a. m.".</summary>
    public static string Time(DateTimeOffset moment, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(moment, zone).ToString("h:mm tt", Spanish);
}
