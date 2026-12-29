using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>Reads the external drives. Needs no administrator rights and changes nothing.</summary>
public sealed class DriveReader
{
    readonly IRawDisks raw;
    readonly Patient<Drive?> drives;
    readonly Patient<RawDevice?> devices;
    readonly Patient<List<(DiskNumber Disk, long Offset, Bytes Length)>?> places;
    readonly Patient<VolumeGlance> glances;
    readonly Patient<Medium?> media;
    readonly Patient<object?> system;
    /// <summary>Each drive as it was when it last answered.</summary>
    readonly ConcurrentDictionary<string, Drive> last = new(StringComparer.OrdinalIgnoreCase);

    public DriveReader() : this(new RealDisks(), TimeSpan.FromSeconds(10)) { }

    /// <param name="patience">After this a drive counts as not responding, and the others are shown without waiting for it.</param>
    internal DriveReader(IRawDisks raw, TimeSpan patience)
    {
        this.raw = raw;
        (drives, system) = (new(patience), new(patience));
        // These need no more than a moment, even from a drive that has to spin up.
        (devices, places, glances, media) = (new(patience / 5), new(patience / 5), new(patience / 5), new(patience / 5));
    }

    /// <summary>All drives that may be shown, or null when Windows can't say which there are.</summary>
    public async Task<IReadOnlyList<Drive>?> Drives()
    {
        try
        {
            if (await System("paths", raw.Paths) is not { } paths || await System("windows", raw.WindowsDisks) is not { } windows
                || await System("volumes", raw.VolumeIds) is not { } ids) return null;
            foreach (var gone in last.Keys.Except(paths, StringComparer.OrdinalIgnoreCase)) last.TryRemove(gone, out _);
            // A volume that doesn't even say where it is, is on the drive that is stuck. Its partition is then shown as unread.
            var found = await Task.WhenAll(ids.Select(async id => (Id: id, Places: (await places.Ask(id.Value, () => raw.Extents(id))).Value ?? [])));
            var volumes = ByDisk(found);
            var all = await Task.WhenAll(paths.Select(p => Drive(p, windows, volumes)));
            return [.. all.OfType<Drive>().OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception e) when (e is Win32Exception or PrepException) { return null; }
    }

    /// <summary>What doesn't depend on one drive. Null when it isn't answered in time.</summary>
    async Task<T?> System<T>(string about, Func<T?> question) where T : class => (await system.Ask(about, question)).Value as T;

    async Task<Drive?> Drive(string path, ImmutableHashSet<DiskNumber> windows, ILookup<DiskNumber, (VolumeId Id, long Offset, Bytes Length)> volumes)
    {
        var (inTime, drive) = await drives.Ask(path, () => raw.Read(path, windows, volumes));
        if (inTime)
        {
            if (drive is null) last.TryRemove(path, out _); else last[path] = drive;
            return drive;
        }
        if (last.TryGetValue(path, out var known))
            return known with { State = DriveState.NotResponding, IsFullyRead = false, Volumes = [.. known.Volumes.Select(v => v with { UsedBytes = null, Writable = false, HoldsNoFiles = false, LeftoverBytes = null })] };
        // Whether it is external must be known, or it isn't shown.
        return (await devices.Ask(path, () => raw.WithoutMedium(path))).Value is { } device && IsListed(device, windows)
            ? DriveMapper.Drive(device, []) with { State = DriveState.NotResponding, IsFullyRead = false } : null;
    }

    /// <summary>Free space, letter and name of each volume. Quick, for noticing files that arrive. Leaves out those that don't answer.</summary>
    public async Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IEnumerable<Volume> volumes)
    {
        var seen = await Task.WhenAll(volumes.Select(v => v.Id).Distinct().Select(async id => (Id: id, Glance: (await glances.Ask(id.Value, () => raw.Glance(id))).Value)));
        return seen.Where(s => s.Glance is not null).ToDictionary(s => s.Id, s => s.Glance ?? throw new UnreachableException());
    }

    /// <summary>What is in each reader or stick now. Windows doesn't tell when a card is put in.</summary>
    public async Task<IReadOnlyDictionary<string, Medium>> Media()
    {
        try
        {
            var paths = await System("paths", raw.Paths) ?? [];
            var seen = await Task.WhenAll(paths.Select(async path => (Path: path, Medium: (await media.Ask(path, () => raw.Medium(path))).Value)));
            return seen.Where(s => s.Medium is not null).ToDictionary(s => s.Path, s => s.Medium ?? throw new UnreachableException(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or PrepException) { return new Dictionary<string, Medium>(); }
    }

    /// <summary>One drive as it is now, by its device path. Null when it isn't there, or may not be listed.</summary>
    public static Drive? Read(string path)
    {
        if (RawReader.WindowsDisks() is not { } windows) return null;
        if (!RawReader.DiskPaths().Contains(path, StringComparer.OrdinalIgnoreCase)) return null;
        var real = new RealDisks();
        return real.Read(path, windows, ByDisk(real.VolumeIds().Select(id => (id, real.Extents(id) ?? []))));
    }

    /// <summary>Tests make their own disks out of files. A released app never lists those.</summary>
    internal static bool IsListed(RawDevice device, ImmutableHashSet<DiskNumber>? windows) =>
        DriveMapper.IsListed(TestMachine.AllowsVirtualDisks && device.Bus == STORAGE_BUS_TYPE.BusTypeFileBackedVirtual ? device with { Bus = STORAGE_BUS_TYPE.BusTypeUsb } : device, windows);

    static ILookup<DiskNumber, (VolumeId Id, long Offset, Bytes Length)> ByDisk(IEnumerable<(VolumeId Id, List<(DiskNumber Disk, long Offset, Bytes Length)> Places)> volumes) =>
        volumes.SelectMany(v => v.Places.Select(p => (p.Disk, Volume: (v.Id, p.Offset, p.Length)))).ToLookup(v => v.Disk, v => v.Volume);

    sealed class RealDisks : IRawDisks
    {
        public List<string> Paths() => RawReader.DiskPaths();
        public ImmutableHashSet<DiskNumber>? WindowsDisks() => RawReader.WindowsDisks();
        public List<VolumeId> VolumeIds() => RawReader.VolumeIds();
        public List<(DiskNumber Disk, long Offset, Bytes Length)>? Extents(VolumeId volume) => RawReader.Extents(volume);
        public RawDevice? WithoutMedium(string path) => RawReader.ReadDevice(path, askMedium: false);
        public VolumeGlance Glance(VolumeId volume) => new(RawReader.Space(volume.Root)?.Free, RawReader.Letter(volume.Root), RawReader.Name(volume.Root));
        public Medium? Medium(string path) => RawReader.Medium(path);

        public Drive? Read(string path, ImmutableHashSet<DiskNumber> windows, ILookup<DiskNumber, (VolumeId Id, long Offset, Bytes Length)> volumes)
        {
            try
            {
                using var disk = Native.Open(path);
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    var device = RawReader.ReadDevice(path, disk);
                    if (!IsListed(device, windows) || device.Number is not { } number) return null;
                    device = device with { Layout = RawReader.Layout(disk) };
                    var drive = DriveMapper.Drive(device, [.. volumes[number].Select(v => RawReader.ReadVolume(v.Id, v.Offset, v.Length))]);
                    // Or half of it may be from the card before.
                    if (RawReader.MediaChanges(disk) == device.MediaChanges) return drive;
                }
                return null;
            }
            catch (Win32Exception) { return null; }   // unplugged just now
        }
    }
}
