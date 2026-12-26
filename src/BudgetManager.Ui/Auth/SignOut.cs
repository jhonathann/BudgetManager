using BudgetManager.Contracts.Auth;
using BudgetManager.Domain.Members;
using BudgetManager.Ui.Outbox;
using BudgetManager.Ui.Shell;
using MudBlazor;

namespace BudgetManager.Ui.Auth;

/// <summary>
/// "Cerrar sesión" (D15): asks first, saying the device is revoked, so coming back takes a new code; for an admin,
/// whether it is the last admin device; and how many movements kept on the device would be lost (D6: a device no longer
/// paired clears them, AuthGate), or that it couldn't tell. Used by the sidebar's account (AccountChip) and the "Más" sheet (phones, #91).
/// </summary>
public sealed class SignOut(DeviceSession session, ApiClient api, IDialogService dialogs, ISnackbar snackbar, MovementOutbox outbox)
{
    public async Task AskAsync()
    {
        var message = "Este dispositivo dejará de tener acceso. Para volver a entrar necesitarás un código nuevo.";
        message += await outbox.LoadAsync() ? outbox.Queue.Count switch
        {
            0 => "",
            1 => " Hay 1 movimiento sin enviar en este dispositivo: se perderá.",
            var count => $" Hay {count} movimientos sin enviar en este dispositivo: se perderán.",
        } : " No se pudo comprobar si hay movimientos sin enviar en este dispositivo; si los hay, se perderán.";
        if (session.IsAdmin)
        {
            message += await LastAdminDeviceAsync() switch
            {
                true => " Es el último dispositivo de administración activo: para volver a entrar habrá que generar un código desde el servidor.",
                false => "",
                null => " No se pudo comprobar si es el último dispositivo de administración activo; si lo es, para volver a entrar habrá que generar un código desde el servidor.",
            };
        }

        var confirmed = await dialogs.ShowMessageBoxAsync("¿Cerrar sesión?", message, yesText: "Cerrar sesión", cancelText: "Cancelar", options: DialogsOnLeaving.Options());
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
