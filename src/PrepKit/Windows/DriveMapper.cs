using System.Collections.Immutable;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>Maps Windows data to a drive. Unreadable content is named, never reported as empty.</summary>
static class DriveMapper
{
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["7C3457EF-0000-11AA-AA11-00306543ECAC"] = "APFS",
        ["48465300-0000-11AA-AA11-00306543ECAC"] = "Mac OS Extended",
        ["53746F72-6167-11AA-AA11-00306543ECAC"] = "Mac OS Extended",   // Core Storage: Fusion and FileVault
        ["52414944-0000-11AA-AA11-00306543ECAC"] = "Mac RAID",
        ["AF"] = "Mac OS Extended",
        ["0FC63DAF-8483-4772-8E79-3D69D8477DE4"] = "Linux",
        ["E6D6D379-F507-44C2-A23C-238F2A3DF928"] = "Linux",
        ["CA7D7CCB-63ED-4C53-861C-1742536059CC"] = "Linux",
        ["0657FD6D-A4AB-43C4-84E5-0933C84B4F4F"] = "Linux",
        ["A19D880F-05FC-4D3B-A006-743F0F84911E"] = "Linux",
        ["82"] = "Linux", ["83"] = "Linux", ["8E"] = "Linux", ["FD"] = "Linux",
        ["E75CAF8F-F680-4CEE-AFA3-B001E56EFC2D"] = "Storage pool",
        ["AF9B60A0-1431-4F62-BC68-3311714A69AD"] = "Dynamic disk",
        ["42"] = "Dynamic disk",
    };

    /// <summary>EFI, Microsoft Reserved, the list of a dynamic disk, and the frames around MBR partitions.</summary>
    static readonly HashSet<string> Service = new(StringComparer.OrdinalIgnoreCase)
    {
        "C12A7328-F81F-11D2-BA4B-00A0C93EC93B", "E3C9E316-0B5C-4DB8-817D-F92DF00215AE", "5808C8AA-7E8F-42E0-85D2-E1E90434CFB3",
        "EF", "05", "0F", "00",
    };

    /// <summary>The kinds Windows itself gives letters to.</summary>
    static readonly HashSet<string> Ordinary = new(StringComparer.OrdinalIgnoreCase)
    {
        "EBD0A0A2-B9E5-4433-87C0-68B6B72699C7", "01", "04", "06", "07", "0B", "0C", "0E",
    };

    /// <summary>The partition Windows adds to every GPT drive for itself. It holds nothing.</summary>
    public static bool IsReserved(RawPartition partition) => partition.Type.Equals("E3C9E316-0B5C-4DB8-817D-F92DF00215AE", StringComparison.OrdinalIgnoreCase);

    public static bool IsExternal(RawDevice device) => (device.IsStuck || (device.HasMedia && device.Size > Bytes.Zero)) && device.Bus switch
    {
        STORAGE_BUS_TYPE.BusTypeUsb => true,
        // Any answer missing counts as internal.
        STORAGE_BUS_TYPE.BusTypeNvme => device is { IsRemovable: true, IsPartOfComputer: false, IsInEnclosure: true },
        _ => false,
    };

    /// <param name="windowsDisks">The disks the running Windows uses. When that isn't known, it could be any.</param>
    public static bool IsListed(RawDevice device, ImmutableHashSet<DiskNumber>? windowsDisks) =>
        windowsDisks is not null && device.Number is { } number && !windowsDisks.Contains(number) && IsExternal(device);

    public static Drive Drive(RawDevice device, IReadOnlyList<RawVolume> rawVolumes)
    {
        var layout = device.Layout;
        var partitions = layout?.Partitions.Where(p => p.Offset > 0).OrderBy(p => p.Offset).ToList() ?? [];
        // Windows makes up a partition at position 0 for a drive without a partition table.
        var bare = partitions.Count == 0 ? rawVolumes.FirstOrDefault(v => v.Offset == 0) : null;
        var hasTable = layout is null || partitions.Count > 0
            || (layout.Style != PartitionStyle.None && !layout.Partitions.Any(p => p.Offset == 0));

        var volumes = ImmutableArray.CreateBuilder<Volume>();
        var withContents = new List<RawPartition>();
        foreach (var partition in partitions)
        {
            var raw = rawVolumes.FirstOrDefault(v => v.Offset == partition.Offset);
            withContents.Add(raw is { Answer: VolumeAnswer.Read } ? partition with { VolumeSerial = raw.Serial, VolumeFormat = raw.Filesystem } : partition);
            if (Service.Contains(partition.Type) && !IsBrokenFrame(partition, partitions)) continue;
            volumes.Add(Volume(device, partition, raw));
        }
        if (bare is not null && bare.Answer != VolumeAnswer.Unrecognised)
        {
            hasTable = true;   // formatted without one: it still has contents to show
            var whole = new RawPartition("07", null, 0, bare.Length);
            withContents.Add(bare.Answer == VolumeAnswer.Read ? whole with { VolumeSerial = bare.Serial, VolumeFormat = bare.Filesystem } : whole);
            volumes.Add(Volume(device, whole, bare));
        }

        return new Drive(device.Path, Model(device), device.Size, BusName(device), Link(device), volumes.ToImmutable())
        {
            Ids = layout is null ? [] : DriveIds.From(layout with { Partitions = [.. withContents] }),
            IsFullyRead = layout is not null && !rawVolumes.Any(v => v.Answer == VolumeAnswer.Failed),
            HasPartitionTable = hasTable,
            State = device.IsOffline ? DriveState.Offline : layout is null ? DriveState.CannotBeRead
                : device.IsReadOnly ? DriveState.ReadOnly : DriveState.Ok,
            DeviceGroup = device.UsbDevice?.Id,
            MediaChanges = device.MediaChanges,
        };
    }

    /// <summary>An MBR drive keeps its fifth partition and further ones in a frame. With none in it, their list may be damaged.</summary>
    static bool IsBrokenFrame(RawPartition partition, List<RawPartition> all) => partition.Type is "05" or "0F"
        && !all.Any(p => p.Type is not ("05" or "0F") && p.Offset > partition.Offset && p.Offset < partition.Offset + partition.Length.Value);

    static Volume Volume(RawDevice device, RawPartition partition, RawVolume? raw)
    {
        var id = raw?.Id ?? new($"{device.Path}#{partition.Offset}");
        var isOrdinary = Ordinary.Contains(partition.Type);
        if (Known.TryGetValue(partition.Type, out var name) || raw is null || raw.Answer is VolumeAnswer.Unrecognised or VolumeAnswer.Failed)
            return new(id, "", raw?.Letter, name ?? "Unknown", partition.Length, null, false) { CanHaveLetter = false };
        if (raw.Answer == VolumeAnswer.Locked)
            return new(id, "", raw.Letter, "BitLocker", partition.Length, null, false) { IsLocked = true, CanHaveLetter = isOrdinary };
        var isDenied = raw.Answer == VolumeAnswer.Denied;
        return new(id, raw.Label, raw.Letter, raw.Filesystem.Length == 0 ? "Unknown" : raw.Filesystem, partition.Length,
            raw.Letter is null || isDenied ? null : raw.Total - raw.Free, !raw.IsReadOnly && !device.IsReadOnly && !isDenied)
        {
            IndexingOff = raw.IndexingOff, IsDenied = isDenied, HoldsNoFiles = raw.HoldsNoFiles, LeftoverBytes = raw.LeftoverBytes,
            CanHaveLetter = isOrdinary,
        };
    }

    static Link? Link(RawDevice device)
    {
        // Windows makes up a serial from the port when the device has none. It has an & in it.
        var usb = device.UsbDevice?.Serial is { Length: > 0 } own && !own.Contains('&') ? own : null;
        var serial = usb ?? (string.IsNullOrWhiteSpace(device.Serial) ? null : device.Serial.Trim());
        return new Link(device.UsbDevice?.BitsPerSecond, device.IsThunderbolt, Serial: serial);
    }

    static string Model(RawDevice device)
    {
        var (vendor, product) = (device.Vendor.Trim(), device.Product.Trim());
        var name = product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? product : $"{vendor} {product}".Trim();
        return name.Length == 0 ? "Drive" : name;
    }

    static string BusName(RawDevice device) => device.Bus switch { STORAGE_BUS_TYPE.BusTypeUsb => "USB", STORAGE_BUS_TYPE.BusTypeNvme => "NVMe", _ => "" };
}
