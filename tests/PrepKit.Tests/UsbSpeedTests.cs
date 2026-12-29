using Windows.Win32.Devices.Usb;

namespace PrepKit.Tests;

public class UsbSpeedTests
{
    const long Gb = 1_000_000_000;

    static USB_NODE_CONNECTION_INFORMATION_EX_V2_FLAGS Flags(bool super = false, bool plus = false) =>
        new() { DeviceIsOperatingAtSuperSpeedOrHigher = super, DeviceIsOperatingAtSuperSpeedPlusOrHigher = plus };
    static USB_NODE_CONNECTION_SUPERSPEEDPLUS_INFORMATION Lanes(ushort gigabits, uint more) =>
        new() { RxSuperSpeedPlus = new() { LaneSpeedMantissa = gigabits, LaneSpeedExponent = 3 }, RxLaneCount = more };

    [Fact]
    public void WithoutLanes()
    {
        Assert.Equal(12_000_000, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbFullSpeed, null, null));
        Assert.Equal(480_000_000, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbHighSpeed, Flags(), null));
        Assert.Equal(5 * Gb, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbSuperSpeed, null, null));
        Assert.Equal(5 * Gb, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbHighSpeed, Flags(super: true), null));   // some hubs still say "high" for USB 3
        Assert.Equal(10 * Gb, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbSuperSpeed, Flags(super: true, plus: true), null));
        Assert.Null(UsbSpeed.Bits(null, null, null));
    }

    [Fact]
    public void WithLanes()
    {
        long? Plus(ushort gigabits, uint more) => UsbSpeed.Bits(USB_DEVICE_SPEED.UsbSuperSpeed, Flags(super: true, plus: true), Lanes(gigabits, more));
        Assert.Equal(10 * Gb, Plus(10, 0));
        Assert.Equal(20 * Gb, Plus(10, 1));
        Assert.Equal(10 * Gb, Plus(5, 1));
        Assert.Equal(10 * Gb, Plus(0, 0));   // an answer without a speed
        Assert.Equal(480_000_000, UsbSpeed.Bits(USB_DEVICE_SPEED.UsbHighSpeed, Flags(), Lanes(10, 1)));   // able to, but connected slower
    }
}
