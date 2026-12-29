using System.Collections.Immutable;

namespace PrepKit;

/// <summary>`SameSerial`: the same drive after a format elsewhere, or another one whose enclosure has the same serial.</summary>
public enum Match { Same, SameSerial, Unclear, Different }

/// <summary>What tells one drive from another, whatever it is called and wherever it is plugged in.</summary>
public sealed record DriveIdentity(Bytes Size, string? Serial, ImmutableHashSet<string> Ids)
{
    public static DriveIdentity Of(Drive drive) => new(drive.Size, NullIfEmpty(drive.Link?.Serial), drive.Ids);

    internal bool HasSerial => NullIfEmpty(Serial) is not null;

    public Match Match(DriveIdentity other)
    {
        if (Ids.Overlaps(other.Ids)) return PrepKit.Match.Same;
        // Some cheap enclosures all carry the same serial, so the size has to agree as well.
        if (HasSerial && Serial == other.Serial && Size == other.Size) return PrepKit.Match.SameSerial;
        var bothHaveSerials = HasSerial && other.HasSerial;
        var bothHaveIds = !Ids.IsEmpty && !other.Ids.IsEmpty;
        if (bothHaveSerials || bothHaveIds) return PrepKit.Match.Different;
        return Size == other.Size ? PrepKit.Match.Unclear : PrepKit.Match.Different;
    }

    /// <summary>The same IDs on another device: a copy, or the drive in another enclosure.</summary>
    internal bool Contradicts(DriveIdentity other) => Size != other.Size || (HasSerial && other.HasSerial && Serial != other.Serial);

    public bool Equals(DriveIdentity? other) =>
        other is not null && Size == other.Size && NullIfEmpty(Serial) == NullIfEmpty(other.Serial) && Ids.SetEquals(other.Ids);

    public override int GetHashCode() => HashCode.Combine(Size, NullIfEmpty(Serial), Ids.Count);

    static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
