using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;

namespace PrepKit;

/// <summary>
/// Notices drives and volumes that come and go. Also counts how often each drive did, so one that was unplugged for a
/// second isn't taken for one that stayed.
/// </summary>
public sealed unsafe class DriveWatcher : IDisposable
{
    readonly GCHandle self;
    readonly List<CM_Unregister_NotificationSafeHandle> notices = [];
    ImmutableDictionary<string, int> sessions = ImmutableDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised on a thread of Windows' own.</summary>
    public event Action? Changed;

    public DriveWatcher()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) throw new PlatformNotSupportedException();
        self = GCHandle.Alloc(this, GCHandleType.Weak);
        foreach (var kind in new[] { PInvoke.GUID_DEVINTERFACE_DISK, PInvoke.GUID_DEVINTERFACE_VOLUME })
        {
            var filter = new CM_NOTIFY_FILTER { cbSize = (uint)sizeof(CM_NOTIFY_FILTER), FilterType = CM_NOTIFY_FILTER_TYPE.CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE };
            filter.u.DeviceInterface.ClassGuid = kind;
            var result = PInvoke.CM_Register_Notification(filter, (void*)GCHandle.ToIntPtr(self), &Notice, out var notice);
            if (result != CONFIGRET.CR_SUCCESS) { Dispose(); throw new PrepException(PrepError.Failed, log: $"Windows doesn’t report drives: {result}"); }
            notices.Add(notice);
        }
    }

    /// <summary>How often each drive came or went since the start. A drive that isn't in it never did.</summary>
    public IReadOnlyDictionary<string, int> Sessions => sessions;
    public int Session(string driveId) => sessions.GetValueOrDefault(driveId);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint Notice(HCMNOTIFICATION notice, void* context, CM_NOTIFY_ACTION action, CM_NOTIFY_EVENT_DATA* data, uint size)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)context).Target is not DriveWatcher watcher) return 0;
            if (action is not (CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL or CM_NOTIFY_ACTION.CM_NOTIFY_ACTION_DEVICEINTERFACEREMOVAL)) return 0;
            if (data->u.DeviceInterface.ClassGuid == PInvoke.GUID_DEVINTERFACE_DISK)
                watcher.Count(new string((char*)Unsafe.AsPointer(ref data->u.DeviceInterface.SymbolicLink.e0)));
            watcher.Changed?.Invoke();
        }
        catch (Exception) { }   // an error must not leave through Windows
        return 0;
    }

    internal void Count(string driveId) => ImmutableInterlocked.AddOrUpdate(ref sessions, driveId, 1, (_, before) => before + 1);

    public void Dispose()
    {
        foreach (var notice in notices) notice.Dispose();   // waits for a notice that is being given
        notices.Clear();
        if (self.IsAllocated) self.Free();
    }
}
