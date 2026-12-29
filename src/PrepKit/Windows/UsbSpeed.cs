using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Devices.Usb;
using Windows.Win32.Foundation;

namespace PrepKit;

/// <summary>
/// The speed a USB device is connected at. Only its hub knows. The hub, not the drive, has to be opened with write
/// access for that, as Microsoft's own USBView does.
/// </summary>
static class UsbSpeed
{
    public static long? Read(Device device)
    {
        if (device.Number(PInvoke.DEVPKEY_Device_Address) is not { } port) return null;
        if (device.WithParents().Skip(1).FirstOrDefault() is not { Id.Length: > 0 } hub) return null;
        try
        {
            if (Device.Interfaces(PInvoke.GUID_DEVINTERFACE_USB_HUB, hub.Id).FirstOrDefault() is not { } path) return null;
            using var handle = Native.Open(path, GENERIC_ACCESS_RIGHTS.GENERIC_WRITE);
            var speed = Native.Ask(handle, PInvoke.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, new USB_NODE_CONNECTION_INFORMATION_EX { ConnectionIndex = port },
                extraRoom: 30 * Unsafe.SizeOf<USB_PIPE_INFO>())?.Speed;
            return Bits((USB_DEVICE_SPEED?)speed, Newer(handle, port), Plus(handle, port));
        }
        catch (Exception e) when (e is Win32Exception or PrepException) { return null; }
    }

    static USB_NODE_CONNECTION_INFORMATION_EX_V2_FLAGS? Newer(SafeFileHandle hub, uint port) =>
        Native.Ask(hub, PInvoke.IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2, new USB_NODE_CONNECTION_INFORMATION_EX_V2
        {
            ConnectionIndex = port, Length = (uint)Unsafe.SizeOf<USB_NODE_CONNECTION_INFORMATION_EX_V2>(), SupportedUsbProtocols = new() { Usb300 = true },
        })?.Flags;

    static USB_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION? Plus(SafeFileHandle hub, uint port) =>
        Native.Ask(hub, PInvoke.IOCTL_USB_GET_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION, new USB_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION
        {
            ConnectionIndex = port, Length = (uint)Unsafe.SizeOf<USB_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION>(),
        });

    internal static long? Bits(USB_DEVICE_SPEED? speed, USB_NODE_CONNECTION_INFORMATION_EX_V2_FLAGS? flags, USB_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION? plus)
    {
        if (flags is { DeviceIsOperatingAtSuperSpeedPlusOrHigher: true })
        {
            if (plus is not { RxSuperSpeedPlus: { LaneSpeedMantissa: > 0 } lane, RxLaneCount: var more }) return 10_000_000_000;
            long unit = lane.LaneSpeedExponent switch { 0 => 1, 1 => 1_000, 2 => 1_000_000, _ => 1_000_000_000 };
            return lane.LaneSpeedMantissa * unit * (more + 1);   // Windows leaves the first lane out of its count
        }
        if (flags is { DeviceIsOperatingAtSuperSpeedOrHigher: true }) return 5_000_000_000;
        return speed switch
        {
            USB_DEVICE_SPEED.UsbLowSpeed or USB_DEVICE_SPEED.UsbFullSpeed => 12_000_000,
            USB_DEVICE_SPEED.UsbHighSpeed => 480_000_000,
            USB_DEVICE_SPEED.UsbSuperSpeed => 5_000_000_000,
            _ => null,
        };
    }
}
