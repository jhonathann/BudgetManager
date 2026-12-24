using BudgetManager.Domain.Members;

namespace BudgetManager.Ui.Auth;

/// <summary>How members and devices read on screen, in Spanish (D28). A new value fails loudly here.</summary>
public static class Labels
{
    public static string Role(MemberRole role) => role switch
    {
        MemberRole.Admin => "Administrador",
        MemberRole.Member => "Miembro",
        _ => throw Unknown(role),
    };

    public static string Platform(DevicePlatform platform) => platform switch
    {
        DevicePlatform.Android => "Android",
        DevicePlatform.Web => "Navegador",
        _ => throw Unknown(platform),
    };

    /// <summary>The name the pairing screen suggests for this device (#108), which the person can change.</summary>
    public static string DefaultDeviceName(DevicePlatform platform) => platform switch
    {
        DevicePlatform.Android => "Teléfono",
        DevicePlatform.Web => "Navegador",
        _ => throw Unknown(platform),
    };

    /// <summary>Why a device ended (D15).</summary>
    public static string Revocation(RevocationReason reason) => reason switch
    {
        RevocationReason.TokenReuse => "Bloqueado por seguridad: su acceso se usó desde otro lugar",
        RevocationReason.Admin => "Revocado por un administrador",
        RevocationReason.Idle => "Vencido tras 90 días sin uso",
        RevocationReason.SignedOut => "Cerró sesión",
        _ => throw Unknown(reason),
    };

    private static ArgumentOutOfRangeException Unknown<T>(T value) => new(nameof(value), value, $"No Spanish label for {typeof(T).Name}.{value}.");
}
