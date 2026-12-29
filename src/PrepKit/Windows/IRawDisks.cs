using System.Collections.Immutable;

namespace PrepKit;

/// <summary>What the <see cref="DriveReader"/> asks Windows, so tests can simulate an unresponsive drive. Any call may block indefinitely.</summary>
interface IRawDisks
{
    List<string> Paths();
    ImmutableHashSet<DiskNumber>? WindowsDisks();
    List<VolumeId> VolumeIds();
    List<(DiskNumber Disk, long Offset, Bytes Length)>? Extents(VolumeId volume);
    Drive? Read(string path, ImmutableHashSet<DiskNumber> windows, ILookup<DiskNumber, (VolumeId Id, long Offset, Bytes Length)> volumes);
    /// <summary>What is known of a drive without touching what is in it.</summary>
    RawDevice? WithoutMedium(string path);
    VolumeGlance Glance(VolumeId volume);
    /// <summary>Null for a drive whose medium can't leave it.</summary>
    Medium? Medium(string path);
}

/// <summary>What is in a reader. <paramref name="Changes"/> is null when nothing is.</summary>
public sealed record Medium(uint? Changes);
