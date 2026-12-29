using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;

namespace PrepKit;

/// <summary>Whether this program may see who runs another account's program. An administrator has that right, but it starts switched off.</summary>
static class OthersPrograms
{
    /// <returns>Whether it could before, or null when it can't be changed.</returns>
    public static unsafe bool? Allow(bool on)
    {
        if (!PInvoke.LookupPrivilegeValue(null, PInvoke.SE_DEBUG_NAME, out var right)) return null;
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent(System.Security.Principal.TokenAccessLevels.AdjustPrivileges | System.Security.Principal.TokenAccessLevels.Query);
        var wanted = new TOKEN_PRIVILEGES { PrivilegeCount = 1 };
        wanted.Privileges.e0 = new() { Luid = right, Attributes = on ? TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED : 0 };
        var before = new TOKEN_PRIVILEGES();
        uint size;
        if (!PInvoke.AdjustTokenPrivileges(new HANDLE(me.Token), false, &wanted, (uint)sizeof(TOKEN_PRIVILEGES), &before, &size)) return null;
        // It also says "yes" to a program that doesn't have the right.
        if (Marshal.GetLastPInvokeError() == (int)WIN32_ERROR.ERROR_NOT_ALL_ASSIGNED) return null;
        // Reports only what was changed.
        return before.PrivilegeCount == 0 ? on : before.Privileges.e0.Attributes.HasFlag(TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED);
    }
}
