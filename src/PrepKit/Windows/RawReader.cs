using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Ioctl;

namespace PrepKit;

/// <summary>Asks Windows about disks and volumes. Changes nothing.</summary>
static class RawReader
{
    public static List<string> DiskPaths() => Device.Interfaces(PInvoke.GUID_DEVINTERFACE_DISK);

    /// <summary>What can be known at once: number, connection, state. Null when the disk went away.</summary>
    /// <param name="askMedium">Not for a drive that hangs: Windows answers the rest by itself.</param>
    public static RawDevice? ReadDevice(string path, bool askMedium = true)
    {
        try
        {
            using var disk = Native.Open(path);
            return ReadDevice(path, disk, askMedium);
        }
        catch (Win32Exception) { return null; }
    }

    /// <summary>Goes up when another card is put in. The question also makes Windows notice.</summary>
    public static uint? MediaChanges(SafeFileHandle disk) => MediaChanges(disk, out _);

    static uint? MediaChanges(SafeFileHandle disk, out bool isEmpty)
    {
        var count = Native.Ask(disk, PInvoke.IOCTL_STORAGE_CHECK_VERIFY2, [], sizeof(uint), out var error);
        isEmpty = error is WIN32_ERROR.ERROR_NOT_READY or WIN32_ERROR.ERROR_NO_MEDIA_IN_DRIVE;
        return count is { Length: >= sizeof(uint) } ? BitConverter.ToUInt32(count) : null;
    }

    /// <summary>What is in a reader or stick. Null for any other drive, which isn't asked further.</summary>
    public static Medium? Medium(string path)
    {
        try
        {
            using var disk = Native.Open(path);
            return Describe(new() { Path = path }, disk).HasRemovableMedia ? new(MediaChanges(disk)) : null;
        }
        catch (Win32Exception) { return null; }
    }

    public static RawDevice ReadDevice(string path, SafeFileHandle disk, bool askMedium = true)
    {
        var raw = new RawDevice { Path = path, Number = Number(disk), IsStuck = !askMedium };
        if (askMedium) raw = raw with { MediaChanges = MediaChanges(disk, out var isEmpty), HasMedia = !isEmpty };
        raw = Describe(raw, disk);
        if (askMedium && raw.HasMedia && Size(disk) is { } size) raw = raw with { Size = size };
        if (Native.Ask<GET_DISK_ATTRIBUTES>(disk, PInvoke.IOCTL_DISK_GET_DISK_ATTRIBUTES) is { Attributes: var attributes })
            raw = raw with { IsOffline = (attributes & PInvoke.DISK_ATTRIBUTE_OFFLINE) != 0, IsReadOnly = (attributes & PInvoke.DISK_ATTRIBUTE_READ_ONLY) != 0 };
        if (askMedium && Native.Ask(disk, PInvoke.IOCTL_DISK_IS_WRITABLE) == WIN32_ERROR.ERROR_WRITE_PROTECT) raw = raw with { IsReadOnly = true };
        return WithConnection(raw);
    }

    static RawDevice Describe(RawDevice raw, SafeFileHandle disk)
    {
        var question = new STORAGE_PROPERTY_QUERY { PropertyId = STORAGE_PROPERTY_ID.StorageDeviceProperty, QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery };
        if (Native.Ask(disk, PInvoke.IOCTL_STORAGE_QUERY_PROPERTY, MemoryMarshal.AsBytes(new ReadOnlySpan<STORAGE_PROPERTY_QUERY>(in question)), 1024, out _) is { } about
            && MemoryMarshal.TryRead(about, out STORAGE_DEVICE_DESCRIPTOR descriptor))
        {
            string Words(uint from) => from > 0 && from < about.Length ? Encoding.ASCII.GetString(about.AsSpan((int)from)).Split('\0')[0].Trim() : "";
            raw = raw with { Vendor = Words(descriptor.VendorIdOffset), Product = Words(descriptor.ProductIdOffset), Serial = Words(descriptor.SerialNumberOffset), Bus = descriptor.BusType, HasRemovableMedia = descriptor.RemovableMedia };
        }
        return raw;
    }

    public static DiskNumber? Number(SafeFileHandle disk) => Native.Ask<STORAGE_DEVICE_NUMBER>(disk, PInvoke.IOCTL_STORAGE_GET_DEVICE_NUMBER) is { } answer ? new(answer.DeviceNumber) : null;
    public static Bytes? Size(SafeFileHandle disk) => Native.Ask<DISK_GEOMETRY_EX>(disk, PInvoke.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX) is { } answer ? new(answer.DiskSize) : null;

    static RawDevice WithConnection(RawDevice raw)
    {
        if (Device.Of(raw.Path) is not { } device) return raw;
        var line = device.WithParents().ToList();
        if (raw.Bus == STORAGE_BUS_TYPE.BusTypeUsb)
        {
            // Skips the parts of a device that is several things at once.
            var usb = line.FirstOrDefault(d => d.Id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) && !d.Id.Contains("&MI_", StringComparison.OrdinalIgnoreCase));
            return usb.Id is null ? raw : raw with { UsbDevice = new UsbDevice(usb.Id, UsbSpeed.Read(usb), usb.Id[(usb.Id.LastIndexOf('\\') + 1)..]) };
        }
        // The disk, or the controller it is, can be unplugged: 2 with asking first, 3 without.
        var policies = line.Take(2).Select(d => d.Number(PInvoke.DEVPKEY_Device_RemovalPolicy)).OfType<uint>().ToList();
        return raw with
        {
            IsRemovable = policies.Count == 0 ? null : policies.Any(p => p is 2 or 3),
            IsPartOfComputer = device.Flag(PInvoke.DEVPKEY_Device_InLocalMachineContainer),
            IsInEnclosure = IsInEnclosure([.. line.Select(d => (d.Id, d.Flag(PInvoke.DEVPKEY_Device_InLocalMachineContainer)))]),
            IsThunderbolt = line.Any(d => $"{d.Text(PInvoke.DEVPKEY_Device_FriendlyName)} {d.Text(PInvoke.DEVPKEY_Device_DeviceDesc)}" is var name
                && (name.Contains("Thunderbolt", StringComparison.OrdinalIgnoreCase) || name.Contains("USB4", StringComparison.OrdinalIgnoreCase))),
        };
    }

    /// <summary>
    /// Whether the drive's controller is plugged into something outside the computer, such as the PCIe switch every Thunderbolt enclosure has.
    /// Being removable proves nothing: Windows says that of an internal disk too when its slot allows swapping.
    /// </summary>
    /// <param name="line">The disk, what it is plugged into, and so on.</param>
    internal static bool? IsInEnclosure(IReadOnlyList<(string Id, bool? PartOfComputer)> line)
    {
        for (var at = 0; at < line.Count - 1; at++)
            if (line[at].Id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) return line[at + 1].PartOfComputer is { } part ? !part : null;
        return null;
    }

    public static RawDisk? Layout(SafeFileHandle disk) =>
        Native.Ask(disk, PInvoke.IOCTL_DISK_GET_DRIVE_LAYOUT_EX, [], DRIVE_LAYOUT_INFORMATION_EX.SizeOf(16), out _) is { } answer ? Layout(answer) : null;

    /// <summary>Null when the answer is cut short.</summary>
    internal static RawDisk? Layout(byte[] answer)
    {
        // An empty table comes without room for a first partition.
        var full = new byte[Math.Max(answer.Length, Unsafe.SizeOf<DRIVE_LAYOUT_INFORMATION_EX>())];
        answer.CopyTo(full, 0);
        ref var layout = ref MemoryMarshal.AsRef<DRIVE_LAYOUT_INFORMATION_EX>(full);
        if (answer.Length < 8) return null;
        var count = (int)layout.PartitionCount;
        if (count > 0 && answer.Length < DRIVE_LAYOUT_INFORMATION_EX.SizeOf(count)) return null;
        switch ((PARTITION_STYLE)layout.PartitionStyle)
        {
            case PARTITION_STYLE.PARTITION_STYLE_GPT:
                var gpt = ImmutableArray.CreateBuilder<RawPartition>();
                foreach (ref var p in layout.PartitionEntry.AsSpan(count))
                    gpt.Add(new(p.Gpt.PartitionType.ToString().ToUpperInvariant(), p.Gpt.PartitionId.ToString().ToUpperInvariant(), p.StartingOffset, new(p.PartitionLength))
                        { NoLetter = p.Gpt.Attributes.HasFlag(GPT_ATTRIBUTES.GPT_BASIC_DATA_ATTRIBUTE_NO_DRIVE_LETTER) });
                return new(PartitionStyle.Gpt, 0, gpt.ToImmutable());
            case PARTITION_STYLE.PARTITION_STYLE_MBR:
                var mbr = ImmutableArray.CreateBuilder<RawPartition>();
                foreach (ref var p in layout.PartitionEntry.AsSpan(count))
                    if (p.Mbr.PartitionType != 0 && p.PartitionLength > 0) mbr.Add(new($"{p.Mbr.PartitionType:X2}", null, p.StartingOffset, new(p.PartitionLength)));
                // A disk without any table is described as one with an empty table and no signature.
                return mbr.Count == 0 && layout.Mbr.Signature == 0 ? new(PartitionStyle.None, 0, []) : new(PartitionStyle.Mbr, layout.Mbr.Signature, mbr.ToImmutable());
            default:
                return new(PartitionStyle.None, 0, []);
        }
    }

    /// <summary>Which disks a volume is on, and where.</summary>
    public static List<(DiskNumber Disk, long Offset, Bytes Length)>? Extents(VolumeId volume) => Extents(volume.Value);

    static List<(DiskNumber Disk, long Offset, Bytes Length)>? Extents(string volume)
    {
        try
        {
            using var handle = Native.Open(volume);
            if (Native.Ask(handle, PInvoke.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, [], VOLUME_DISK_EXTENTS.SizeOf(8), out _) is not { } answer
                || answer.Length < Unsafe.SizeOf<VOLUME_DISK_EXTENTS>()) return null;
            ref var extents = ref MemoryMarshal.AsRef<VOLUME_DISK_EXTENTS>(answer);
            var count = (int)extents.NumberOfDiskExtents;
            if (answer.Length < VOLUME_DISK_EXTENTS.SizeOf(count)) return null;
            var found = new List<(DiskNumber, long, Bytes)>();
            foreach (ref var e in extents.Extents.AsSpan(count)) found.Add((new(e.DiskNumber), e.StartingOffset, new(e.ExtentLength)));
            return found;
        }
        catch (Win32Exception) { return null; }
    }

    /// <summary>All volumes, also those without a letter.</summary>
    public static List<VolumeId> VolumeIds()
    {
        var name = new char[64];
        using var find = PInvoke.FindFirstVolume(name);
        if (find.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var ids = new List<VolumeId>();
        do ids.Add(new(Native.Text(name).TrimEnd('\\'))); while (PInvoke.FindNextVolume((HANDLE)find.DangerousGetHandle(), name));
        if (Native.LastError is not WIN32_ERROR.ERROR_NO_MORE_FILES and var error) throw new Win32Exception((int)error);
        return ids;
    }

    public static RawVolume ReadVolume(VolumeId id, long offset, Bytes length)
    {
        var root = id.Root;
        var raw = new RawVolume(id, offset, length) { Letter = Letter(root) };
        var (label, filesystem) = (new char[261], new char[261]);
        if (!PInvoke.GetVolumeInformation(root, label, out var serial, out _, out var flags, filesystem)) return raw with { Answer = Refusal() };
        raw = raw with { Label = Native.Text(label), Filesystem = Native.Text(filesystem), Serial = serial, IsReadOnly = (flags & PInvoke.FILE_READ_ONLY_VOLUME) != 0 };
        if (raw.Filesystem == "RAW") return raw with { Answer = VolumeAnswer.Unrecognised };
        if (Space(root) is not var (_, total, free)) return raw with { Answer = Refusal() };
        raw = raw with { Answer = VolumeAnswer.Read, Total = total, Free = free, LeftoverBytes = SpeedTest.Leftover(root) };
        if (raw.Filesystem != "NTFS") return raw;
        var attributes = PInvoke.GetFileAttributes(root);
        return raw with
        {
            IndexingOff = attributes == uint.MaxValue ? null : ((FileAttributes)attributes).HasFlag(FileAttributes.NotContentIndexed),
            HoldsNoFiles = total - free > Drive.EmptyLimit && FileSearch.HoldsNoFiles(root),
        };
    }

    static VolumeAnswer Refusal() => Marshal.GetLastPInvokeError() switch
    {
        (int)WIN32_ERROR.ERROR_UNRECOGNIZED_VOLUME => VolumeAnswer.Unrecognised,
        var code when code == HRESULT.FVE_E_LOCKED_VOLUME => VolumeAnswer.Locked,
        (int)WIN32_ERROR.ERROR_ACCESS_DENIED => VolumeAnswer.Denied,
        _ => VolumeAnswer.Failed,
    };

    /// <summary>Null when Windows can't say.</summary>
    public static (Bytes Available, Bytes Total, Bytes Free)? Space(string root) =>
        PInvoke.GetDiskFreeSpaceEx(root, out var available, out var total, out var free) ? (new((long)available), new((long)total), new((long)free)) : null;

    /// <summary>Null when it can't be read.</summary>
    public static string? Name(string root)
    {
        var label = new char[261];
        return PInvoke.GetVolumeInformation(root, label, out _, out _, out _, new char[261]) ? Native.Text(label) : null;
    }

    public static unsafe char? Letter(string root)
    {
        var names = new char[1024];
        fixed (char* room = names)
            if (!PInvoke.GetVolumePathNamesForVolumeName(root, room, (uint)names.Length, out var size)) return null;
            else return new string(names, 0, (int)size).Split('\0').FirstOrDefault(n => n.Length == 3 && n[1] == ':')?[0];
    }

    /// <summary>
    /// The disks that hold a part of the running Windows: its folder, start-up partition, page files, user folders
    /// and ProgramData. Null when any of that can't be found out, and then every disk counts as one of them.
    /// </summary>
    public static ImmutableHashSet<DiskNumber>? WindowsDisks()
    {
        try
        {
            var files = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Windows, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify),
                AppContext.BaseDirectory,
            };
            const string memory = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
            if (Registry.GetValue(memory, "ExistingPageFiles", null) is string[] pages)
                files.AddRange(pages.Select(p => p.StartsWith(@"\??\", StringComparison.Ordinal) ? p[4..] : p).Where(p => p.Length > 0));
            if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList", "ProfilesDirectory", null) is string profiles)
                files.Add(Environment.ExpandEnvironmentVariables(profiles));
            if (files.Any(string.IsNullOrEmpty)) return null;

            var disks = ImmutableHashSet.CreateBuilder<DiskNumber>();
            foreach (var file in files.Select(f => f.ToUpperInvariant()).Distinct())
            {
                var (root, volume) = (new char[1024], new char[64]);
                if (!PInvoke.GetVolumePathName(file, root)) return null;
                // Running from a network folder doesn't use a disk of this computer.
                if (!PInvoke.GetVolumeNameForVolumeMountPoint(Native.Text(root), volume)) { if (file == AppContext.BaseDirectory.ToUpperInvariant()) continue; return null; }
                if (Extents(Native.Text(volume).TrimEnd('\\')) is not { Count: > 0 } extents) return null;
                disks.UnionWith(extents.Select(e => e.Disk));
            }
            if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\Setup", "SystemPartition", null) is not string system) return null;
            if (Extents(@"\\?\GLOBALROOT" + system) is not { Count: > 0 } start) return null;
            disks.UnionWith(start.Select(e => e.Disk));
            return disks.ToImmutable();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
}
