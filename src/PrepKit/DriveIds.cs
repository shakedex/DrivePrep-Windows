using System.Collections.Immutable;

namespace PrepKit;

enum PartitionStyle { None, Mbr, Gpt }

/// <param name="Type">The GPT type as a GUID, or the MBR type in hex.</param>
sealed record RawPartition(string Type, string? UniqueId, long Offset, Bytes Length, uint? VolumeSerial = null, string? VolumeFormat = null)
{
    /// <summary>Marked so that Windows doesn't give it a drive letter by itself. GPT only.</summary>
    public bool NoLetter { get; init; }
}

sealed record RawDisk(PartitionStyle Style, uint MbrSignature, ImmutableArray<RawPartition> Partitions);

/// <summary>
/// The IDs that tell one drive from another. One that two drives can share is worse than none, because a single
/// shared ID makes them the same drive.
/// </summary>
static class DriveIds
{
    const string EfiType = "C12A7328-F81F-11D2-BA4B-00A0C93EC93B";
    const string EfiMbrType = "EF";

    public static ImmutableHashSet<string> From(RawDisk disk)
    {
        var ids = ImmutableHashSet.CreateBuilder<string>();
        foreach (var partition in disk.Partitions)
        {
            if (disk.Style == PartitionStyle.Gpt && Guid.TryParse(partition.UniqueId, out var id) && id != Guid.Empty)
                ids.Add($"gpt:{id.ToString().ToUpperInvariant()}");
            // Position 0 is Windows' stand-in for a drive that has no partition table.
            if (disk.Style == PartitionStyle.Mbr && disk.MbrSignature != 0 && partition.Offset > 0)
                ids.Add($"mbr:{disk.MbrSignature:X8}:{partition.Offset}:{partition.Length}");
            // Every Mac gives the EFI volume the same serial.
            var isEfi = partition.Type.Equals(EfiType, StringComparison.OrdinalIgnoreCase)
                || partition.Type.Equals(EfiMbrType, StringComparison.OrdinalIgnoreCase);
            if (!isEfi && partition is { VolumeSerial: not (null or 0), VolumeFormat: { Length: > 0 } format })
                ids.Add($"vol:{format}:{partition.VolumeSerial:X8}:{partition.Length}");
        }
        return ids.ToImmutable();
    }
}
