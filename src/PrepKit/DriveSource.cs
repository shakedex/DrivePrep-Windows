namespace PrepKit;

/// <summary>The connected drives, as the window sees them. It can only look and eject.</summary>
public interface IDriveSource
{
    /// <summary>A drive or volume came or went. Raised on any thread.</summary>
    event Action? Changed;
    /// <summary>Null when they can't be read.</summary>
    Task<IReadOnlyList<Drive>?> Drives();
    Drive? Read(string id);
    /// <summary>Without those that give no answer.</summary>
    Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IEnumerable<Volume> volumes);
    /// <summary>What is in each reader or stick now, by drive.</summary>
    Task<IReadOnlyDictionary<string, Medium>> Media();
    /// <summary>Not unplugged since this was read, not even for a second.</summary>
    bool StayedConnected(Drive drive);
    /// <summary>Names of all disks on the USB device this drive is on.</summary>
    IReadOnlyList<string> OnSameDevice(Drive drive);
    /// <summary>A card in a reader, which leaves on its own.</summary>
    bool IsCard(Drive drive);
    /// <summary>With everything else on the same device.</summary>
    void Eject(Drive drive);
}

public sealed class DriveSource : IDriveSource, IDisposable
{
    readonly DriveReader reader = new();
    readonly Lock making = new();
    DriveWatcher? watcher;

    public event Action? Changed;

    /// <summary>Required to detect swapped drives. If it fails, no drives are shown.</summary>
    DriveWatcher Watcher()
    {
        lock (making)
        {
            if (watcher is not null) return watcher;
            watcher = new DriveWatcher();
            watcher.Changed += () => Changed?.Invoke();
            return watcher;
        }
    }

    public async Task<IReadOnlyList<Drive>?> Drives()
    {
        DriveWatcher watching;
        try { watching = Watcher(); } catch (PrepException) { return null; }
        var before = watching.Sessions;   // first: a drive swapped while it is being read then counts as swapped
        return await reader.Drives() is { } drives ? [.. drives.Select(d => d with { Session = before.GetValueOrDefault(d.Id) })] : null;
    }

    public Drive? Read(string id) => DriveReader.Read(id);
    public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IEnumerable<Volume> volumes) => reader.Glance(volumes);
    public Task<IReadOnlyDictionary<string, Medium>> Media() => reader.Media();
    public bool StayedConnected(Drive drive) => Watcher().Session(drive.Id) == drive.Session;
    public IReadOnlyList<string> OnSameDevice(Drive drive) => drive.DeviceGroup is { } group ? [.. Ejector.OnDevice(group).Where(d => d.HasMedia).Select(d => d.Path)] : [drive.Id];
    public bool IsCard(Drive drive) => RawReader.ReadDevice(drive.Id) is { } device && Ejector.IsCard(device, drive.DeviceGroup is { } group ? Ejector.OnDevice(group).Count : 1);
    public void Eject(Drive drive) => Ejector.Eject(drive.Id);
    public void Dispose() => watcher?.Dispose();
}
