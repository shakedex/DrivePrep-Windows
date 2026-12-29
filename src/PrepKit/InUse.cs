using System.Security.AccessControl;
using System.Security.Principal;

namespace PrepKit;

/// <summary>Tells the installer that a part of the app is running. It then waits instead of replacing files under it.</summary>
public static class InUse
{
    /// <summary>The installer knows this name too.</summary>
    const string Name = @"Global\DrivePrep.InUse";

    static Mutex? held;

    public static void Tell() => held ??= Make(Name);

    internal static Mutex? Make(string name)
    {
        // The helper may run as another account than the window. Either has to keep the mark when the other one ends first.
        var everyone = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        var access = new MutexSecurity();
        access.AddAccessRule(new(everyone, MutexRights.Synchronize | MutexRights.ReadPermissions, AccessControlType.Allow));
        using (var me = WindowsIdentity.GetCurrent())
            if (me.User is { } own) access.AddAccessRule(new(own, MutexRights.FullControl, AccessControlType.Allow));
        try { return MutexAcl.Create(false, name, out _, access); }
        catch (UnauthorizedAccessException)
        {
            try { return MutexAcl.OpenExisting(name, MutexRights.Synchronize); }
            catch (Exception e) when (e is UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { return null; }
        }
    }
}
