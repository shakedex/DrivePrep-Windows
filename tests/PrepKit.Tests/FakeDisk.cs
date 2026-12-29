using System.Collections.Immutable;

namespace PrepKit.Tests;

/// <summary>A disk that only exists here. Writes down all that is done to it.</summary>
sealed class FakeDisk : IDisks, IDisk
{
    public List<string> Did { get; } = [];
    public Drive? Now;
    Drive Here => Now ?? throw new PrepException(PrepError.DriveChanged);
    public RawDisk Table = new(PartitionStyle.Gpt, 0, [new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7", "11111111-1111-1111-1111-111111111111", 1 << 20, new(900))]);
    /// <summary>What happens at a step, before it is done.</summary>
    public Dictionary<string, Action> At { get; } = [];
    public HashSet<char> Taken { get; } = [];
    public char? WindowsGives;
    public int Missing;
    /// <summary>How many times the lock is only had after waiting for another program.</summary>
    public int Waits;
    public bool ClearDoesNothing, RemoveDoesNothing, ComesBackAsMbr, FormatsWrong, LettersNotAllowed = true, IndexingStays, NameStays, GoneAfterwards;
    public bool IsLocked { get; private set; }
    bool isUnplugged, isOpen;

    public FakeDisk(Drive drive) => Now = drive;
    public void Unplug() => isUnplugged = true;

    void Do(string step)
    {
        Assert.True(isOpen, $"{step} without the disk open");
        if (At.GetValueOrDefault(step.Split(' ')[0]) is { } first) first();
        if (isUnplugged) throw new PrepException(PrepError.DriveChanged);
        Did.Add(step);
    }

    /// <summary>Counts the reads, for what changes between two of them.</summary>
    public int Reads { get; private set; }
    public Drive? Read(string id) { Reads++; return Now?.Id == id ? Now : null; }
    public IDisk Open(string id) { if (Now?.Id != id) throw new PrepException(PrepError.DriveChanged); isOpen = true; return this; }
    public void Dispose() { isOpen = false; Assert.False(IsLocked); }
    public void StillThere() { if (isUnplugged) throw new PrepException(PrepError.DriveChanged); }
    public RawDisk Layout() { StillThere(); return Table; }

    public IDisposable LockVolumes(out bool waited) { waited = Waits-- > 0; Do("lock"); IsLocked = true; return new Release(this); }
    sealed class Release(FakeDisk disk) : IDisposable { public void Dispose() { disk.IsLocked = false; disk.Did.Add("unlock"); } }

    public void EjectCard() => Do("eject-card");
    public void Clear() { Do("clear"); Assert.True(IsLocked); if (!ClearDoesNothing) Wipe(); }
    public void RemovePartitions() { Do("remove"); if (!RemoveDoesNothing) Wipe(); }
    void Wipe()
    {
        Table = new(ComesBackAsMbr ? PartitionStyle.Mbr : PartitionStyle.None, 0, []);
        Now = Here with { Volumes = [], Ids = [] };
    }
    public void MakeGpt() { Do("gpt"); Table = new(PartitionStyle.Gpt, 0, []); }
    public VolumeId CreatePartition()
    {
        Do("partition");
        Now = Here with { Volumes = [new(new("new"), "", WindowsGives, "Unknown", new(900), null, true)], Ids = ["gpt:NEW"] };
        return new("new");
    }
    void Change(Func<Volume, Volume> change) => Now = Here with { Volumes = [change(Here.Volumes[0]), .. Here.Volumes.Skip(1)] };
    public void Format(VolumeId volume, DiskFormat format, string name)
    {
        Do($"format {format} {name}");
        Change(v => v with { Name = name, Filesystem = FormatsWrong ? "FAT32" : format.Label(), UsedBytes = new(0), IndexingOff = format == DiskFormat.Ntfs ? false : null });
        if (GoneAfterwards) Now = null;
    }
    public char? Letter(VolumeId volume) => Here.Volumes.First(v => v.Id == volume).Letter;
    public bool GiveLetter(VolumeId volume, char letter)
    {
        Do($"letter {letter}");
        if (!Taken.Add(letter)) return false;
        Now = Here with { Volumes = [.. Here.Volumes.Select(v => v.Id == volume ? v with { Letter = letter } : v)] };
        return true;
    }
    public void AllowLetter(VolumeId volume) => Do("allow-letter");
    public void Rename(VolumeId volume, string name) { Do($"rename {name}"); if (!NameStays) Change(v => v with { Name = name }); }
    public void TurnIndexingOff(VolumeId volume) { Do("indexing"); if (!IndexingStays) Change(v => v with { IndexingOff = true }); }
    public void CreateFolders(VolumeId volume, ImmutableArray<string> folders) => Do($"folders {string.Join(",", folders)}");
    public int MissingFolders(VolumeId volume, ImmutableArray<string> folders) => Missing;
}
