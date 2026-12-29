using System.Text.RegularExpressions;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>Windows' "safely remove". Forces nothing: when something uses the drive, Windows refuses.</summary>
static partial class Ejector
{
    /// <summary>All disks on the same USB device, also those the app doesn't show.</summary>
    public static List<RawDevice> OnDevice(string group) =>
        // First without asking what is in them, so another drive that hangs doesn't hold this up.
        [.. RawReader.DiskPaths().Where(p => RawReader.ReadDevice(p, askMedium: false)?.UsbDevice?.Id == group).Select(p => RawReader.ReadDevice(p)).OfType<RawDevice>()];

    /// <summary>Whether only the card should go, and its reader stay. Windows can't tell a reader from a stick by itself.</summary>
    public static bool IsCard(RawDevice device, int disksOnDevice) =>
        device.HasRemovableMedia && device.Bus == STORAGE_BUS_TYPE.BusTypeUsb && (disksOnDevice > 1 || ReaderName().IsMatch($"{device.Vendor} {device.Product}"));

    public static void Eject(string path)
    {
        var device = Target(path);
        var name = new char[260];
        var type = PNP_VETO_TYPE.PNP_VetoTypeUnknown;
        for (var attempt = 0; attempt < 6; attempt++)
        {
            if (attempt > 0) Thread.Sleep(500);   // it may only have been this app, looking at the drive
            Array.Clear(name);
            var result = PInvoke.CM_Request_Device_Eject(device.Node, out type, name, 0);
            if (result == CONFIGRET.CR_SUCCESS && type == PNP_VETO_TYPE.PNP_VetoTypeUnknown) return;
            if (result is not (CONFIGRET.CR_SUCCESS or CONFIGRET.CR_REMOVE_VETOED)) throw new PrepException(result == CONFIGRET.CR_ACCESS_DENIED ? PrepError.Refused : PrepError.Failed, log: $"Windows didn’t eject it: {result}");
        }
        throw Refusal(type, Native.Text(name));
    }

    internal static PrepException Refusal(PNP_VETO_TYPE type, string by)
    {
        var log = $"Windows didn’t eject it: {type} {by}";
        return type switch
        {
            PNP_VETO_TYPE.PNP_VetoWindowsApp or PNP_VETO_TYPE.PNP_VetoWindowsService when by.Length > 0 => new(PrepError.InUse, $"Still in use by {Path.GetFileName(by)}", log),
            PNP_VETO_TYPE.PNP_VetoInsufficientRights => new(PrepError.Refused, log: log),
            PNP_VETO_TYPE.PNP_VetoIllegalDeviceRequest or PNP_VETO_TYPE.PNP_VetoNonDisableable => new(PrepError.Failed, "Windows can’t eject it", log),
            _ => new(PrepError.InUse, log: log),
        };
    }

    /// <summary>The whole USB device. For others the disk's controller, when that can be unplugged, or the disk.</summary>
    static Device Target(string path)
    {
        var raw = RawReader.ReadDevice(path) ?? throw new PrepException(PrepError.DriveChanged);
        if (raw.UsbDevice is { } usb) return Device.Named(usb.Id) ?? throw new PrepException(PrepError.DriveChanged);
        var line = (Device.Of(path) ?? throw new PrepException(PrepError.DriveChanged)).WithParents().Take(2).ToList();
        return line.Count == 2 && line[1].Number(PInvoke.DEVPKEY_Device_RemovalPolicy) is 2 or 3 ? line[1] : line[0];
    }

    [GeneratedRegex(@"card|reader|\bSD|MMC|\bCF|\bMulti|MassStorageClass|STORAGE DEVICE", RegexOptions.IgnoreCase)]
    private static partial Regex ReaderName();
}
