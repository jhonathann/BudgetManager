using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Shell;
using MudBlazor;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// "Cerrar sesión" (D15): asks first, saying the device is revoked, so coming back takes a new code, and, for an admin,
/// whether it is the last admin device. Used by the sidebar's account (AccountChip) and the "Más" sheet (phones, #91).
/// </summary>
public sealed class SignOut(DeviceSession session, ApiClient api, IDialogService dialogs, ISnackbar snackbar)
{
    public async Task AskAsync()
    {
        var message = "Este dispositivo dejará de tener acceso. Para volver a entrar necesitarás un código nuevo.";
        if (session.IsAdmin)
        {
            message += await LastAdminDeviceAsync() switch
            {
                true => " Es el último dispositivo de administración activo: para volver a entrar habrá que generar un código desde el servidor.",
                false => "",
                null => " No se pudo comprobar si es el último dispositivo de administración activo; si lo es, para volver a entrar habrá que generar un código desde el servidor.",
            };
        }

        var confirmed = await dialogs.ShowMessageBoxAsync("¿Cerrar sesión?", message, yesText: "Cerrar sesión", cancelText: "Cancelar");
        if (confirmed != true)
        {
            return;
        }

        if (!await session.SignOutAsync())
        {
            snackbar.Add("No se pudo cerrar la sesión. Revisa tu conexión e inténtalo de nuevo.", Severity.Error);
        }
    }

    /// <summary>
    /// Whether signing out would leave no admin with an active device: getting back in would then take
    /// pair-device on the server (D15). Null if the member list couldn't be read: the dialog says so.
    /// </summary>
    private async Task<bool?> LastAdminDeviceAsync()
    {
        var members = (await api.GetAsync<List<MemberResponse>>("api/members")).Value;
        if (members is null)
        {
            return null;
        }

        return members.Where(m => m.Role == MemberRole.Admin && m.DeactivatedAt is null)
            .Sum(m => m.Devices.Count(d => d.RevokedAt is null)) == 1;
    }
}
