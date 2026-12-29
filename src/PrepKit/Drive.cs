using System.Collections.Immutable;

namespace PrepKit;

public enum DriveState { Ok, Offline, ReadOnly, NotResponding, CannotBeRead }

/// <summary>One volume, or a partition Windows can't read.</summary>
public sealed record Volume(VolumeId Id, string Name, char? Letter, string Filesystem, Bytes Size, Bytes? UsedBytes, bool Writable)
{
    /// <summary>Null when unknown, or not NTFS.</summary>
    public bool? IndexingOff { get; init; }
    /// <summary>Windows doesn't let this app look inside.</summary>
    public bool IsDenied { get; init; }
    /// <summary>Locked by BitLocker.</summary>
    public bool IsLocked { get; init; }
    /// <summary>A full search found no file. Only looked for on NTFS above the empty limit.</summary>
    public bool HoldsNoFiles { get; init; }
    /// <summary>Size of a speed test file that a crash or a pulled cable left here.</summary>
    public Bytes? LeftoverBytes { get; init; }
    /// <summary>False for Mac, Linux and unknown partitions: with a letter, Windows would offer to format them.</summary>
    public bool CanHaveLetter { get; init; } = true;

    public bool IsMounted => Letter is not null;
    public Bytes FileBytes => HoldsNoFiles ? Bytes.Zero : UsedBytes ?? Bytes.Zero;
}

/// <summary>What can change on a volume without Windows telling anyone. Cheap to read, so it is looked at again and again.</summary>
public sealed record VolumeGlance(Bytes? Free, char? Letter, string? Name);

/// <summary>How the drive is attached right now.</summary>
public sealed record Link(long? UsbBitsPerSecond = null, bool Thunderbolt = false, string? Product = null, string? Serial = null);

/// <summary>One external drive. <paramref name="Id"/> is Windows' device path, which no two connected drives share.</summary>
public sealed record Drive(string Id, string Model, Bytes Size, string Bus, Link? Link, ImmutableArray<Volume> Volumes)
{
    /// <summary>Of its partitions and volumes. See <see cref="DriveIds"/>.</summary>
    public ImmutableHashSet<string> Ids { get; init; } = [];
    /// <summary>False when some part of it gave no answer. A partition that is only unreadable did answer.</summary>
    public bool IsFullyRead { get; init; } = true;
    public bool HasPartitionTable { get; init; } = true;
    public DriveState State { get; init; }
    /// <summary>Which stay this is: it changes each time the drive is plugged in or out while the window is open.</summary>
    public int Session { get; init; }
    /// <summary>
    /// How often Windows noticed another card in the reader, or null when it can't say. To Windows a reader is one drive, whatever card is in it.
    /// </summary>
    public uint? MediaChanges { get; init; }
    /// <summary>The USB device it is on. Both bays of an enclosure share it.</summary>
    public string? DeviceGroup { get; init; }

    /// <summary>Below this it holds no files: an empty volume still takes a few megabytes.</summary>
    public static readonly Bytes EmptyLimit = 100 * Bytes.MB;
    const long SlowBelow = 4_000_000_000;

    /// <summary>Everything on the drive that could be read.</summary>
    public Bytes UsedBytes => Volumes.Sum(v => v.UsedBytes ?? Bytes.Zero);
    public bool HasFiles => Volumes.Sum(v => v.FileBytes) > EmptyLimit;
    public bool HasUnread => !WasRead || !HasPartitionTable || Volumes.Any(v => v.UsedBytes is null);
    /// <summary>Only when all of the drive could be read.</summary>
    public bool IsEmpty => !Volumes.IsEmpty && !Volumes.Any(v => v.IsDenied) && !HasUnread && !HasFiles;
    public bool HoldsNoVolumes => Volumes.IsEmpty && WasRead && HasPartitionTable;
    /// <summary>An offline drive may hold anything, whatever else is known about it.</summary>
    bool WasRead => IsFullyRead && State is DriveState.Ok or DriveState.ReadOnly;

    /// <summary>"USB 3.2, 10 Gb/s", "Thunderbolt", "USB 2, 480 Mb/s"</summary>
    public string Connection => Link switch
    {
        { UsbBitsPerSecond: { } bits } => bits switch
        {
            < 400_000_000 => "USB 1.1, 12 Mb/s",
            < SlowBelow => "USB 2, 480 Mb/s",
            < 9_000_000_000 => "USB 3, 5 Gb/s",
            < 19_000_000_000 => "USB 3.2, 10 Gb/s",
            < 39_000_000_000 => "USB 3.2, 20 Gb/s",
            _ => $"USB4, {bits / 1_000_000_000} Gb/s",
        },
        { Thunderbolt: true } => "Thunderbolt",
        _ => Bus.Length == 0 ? "Unknown" : Bus,
    };

    /// <summary>Connected at USB 2 speed or slower: a wrong cable, port or hub.</summary>
    public bool IsSlowLink => Link?.UsbBitsPerSecond < SlowBelow;
    public bool IsMounted => Volumes.Any(v => v.IsMounted);

    /// <summary>The volume that is renamed, foldered and tested: the largest mounted one, or else the largest.</summary>
    public Volume? MainVolume => Volumes.Where(v => v.IsMounted).MaxBy(v => v.Size) ?? Volumes.MaxBy(v => v.Size);

    public bool IsSameDevice(Drive other) =>
        Id == other.Id && Size == other.Size && Model == other.Model && Link?.Serial == other.Link?.Serial && MediaChanges == other.MediaChanges;
}
