using PrepKit;
using Windows.Win32;
using Windows.Win32.Devices.Usb;
using Windows.Win32.Foundation;

/// <summary>A disk the checks may erase.</summary>
interface ITestDisk : IDisposable
{
    string Id { get; }
    Drive Read();
    void Detach();
    void Attach();
}

/// <summary>The one connected drive whose serial is listed in this computer's mark. Any doubt which one it is, and nothing runs.</summary>
sealed class RealDrive : ITestDisk
{
    readonly string hub;
    readonly uint port;
    public string Id { get; }

    public RealDrive()
    {
        var allowed = TestMachine.ErasableSerials(TestMachine.Read());
        var own = RawReader.WindowsDisks() ?? throw new InvalidOperationException("It isn't known which disks Windows runs from");
        var found = RawReader.DiskPaths().Select(p => RawReader.ReadDevice(p)).OfType<RawDevice>().Where(d => allowed.Contains(d.Serial)).ToList();
        if (found is not [{ UsbDevice: { } device } only] || !DriveReader.IsListed(only, own))
            throw new InvalidOperationException($"{found.Count} connected drives may be erased, or it isn't an external USB drive");
        Id = only.Path;
        var line = (Device.Named(device.Id) ?? throw new InvalidOperationException("Its USB device isn't there")).WithParents().Take(2).ToList();
        port = line[0].Number(PInvoke.DEVPKEY_Device_Address) ?? throw new InvalidOperationException("Its USB port isn't known");
        hub = Device.Interfaces(PInvoke.GUID_DEVINTERFACE_USB_HUB, line[1].Id).Single();
        Console.WriteLine($"Using {only.Vendor}{only.Product}, {ByteText.For(only.Size)}, serial {only.Serial}, disk {only.Number}");
    }

    public Drive Read() => DriveReader.Read(Id) ?? throw new InvalidOperationException("It can't be read");
    public bool IsThere => RawReader.DiskPaths().Contains(Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>Switches its USB port off and on. To Windows and to every program that is the plug being pulled and put back.</summary>
    public void Detach()
    {
        using var handle = Native.Open(hub, GENERIC_ACCESS_RIGHTS.GENERIC_WRITE);
        if (Native.Ask(handle, PInvokeProbe.IOCTL_USB_HUB_CYCLE_PORT, new USB_CYCLE_PORT_PARAMS { ConnectionIndex = port }) is not { } answer)
            throw new InvalidOperationException($"The USB port didn't switch off: {Native.LastError}");
        if (answer.StatusReturned != 0) throw new InvalidOperationException($"The USB port didn't switch off: {answer.StatusReturned:X8}");
        for (var n = 0; n < 200 && IsThere; n++) Thread.Sleep(10);
    }

    public void Attach()
    {
        for (var n = 0; n < 120; n++, Thread.Sleep(250))
            if (IsThere && DriveReader.Read(Id) is { IsFullyRead: true }) return;
        throw new InvalidOperationException("It didn't come back");
    }

    public void Dispose() { }
}
