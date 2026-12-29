using System.Collections.Immutable;

namespace PrepKit;

/// <summary>
/// Erases, renames and sets up a drive. Doesn't rely on its input: it reads the drive and the protected list itself, and
/// what the drive says at the end is the answer, not what the steps reported.
/// </summary>
sealed class Prepper(IDisks disks, ProtectedDrives protectedDrives)
{
    /// <summary>How long to wait before asking Windows again.</summary>
    public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Asked right before the first change: was the drive never unplugged since the user clicked?</summary>
    public Func<bool> StayedConnected { get; init; } = () => true;

    void MustHaveStayed()
    {
        if (!StayedConnected()) throw new PrepException(PrepError.DriveChanged, log: "It was unplugged after the click");
    }

    /// <param name="selected">The drive as the user saw it.</param>
    /// <param name="freeLetters">Free for the user too. This program can't see the network drives they connected.</param>
    public PrepResult Prepare(Drive selected, PrepOptions options, ImmutableArray<char> freeLetters, Action<PrepStep> progress)
    {
        progress(new(PrepStage.Checking));
        FolderTree.Check(options.Folders);
        var newName = options.Name ?? "";
        if (options.Format is not null) CheckName(newName, options.Format);
        using var disk = disks.Open(selected.Id);   // first, so a drive swapped after this is noticed
        var drive = disks.Read(selected.Id) ?? throw new PrepException(PrepError.DriveChanged);

        if (options.Format is not { } format)
        {
            DriveCheck.Verify(selected, drive, protectedDrives.Now());
            MustHaveStayed();
            var current = drive.MainVolume;
            if (current is not { IsMounted: true }) throw new PrepException(PrepError.NotMounted);
            if (current.IsDenied) throw new PrepException(PrepError.NoAccess);
            if (!current.Writable) throw new PrepException(PrepError.ReadOnly);
            if (current.Id != selected.MainVolume?.Id) throw new PrepException(PrepError.DriveChanged, log: "Another volume is the largest now");
            if (options.Name is { } name && name != current.Name)
            {
                CheckName(name, current.Filesystem == "NTFS" ? DiskFormat.Ntfs : DiskFormat.ExFat);   // FAT32 has exFAT's limit
                progress(new(PrepStage.Renaming));
                disk.StillThere();
                disk.Rename(current.Id, name);
            }
            return SetUp(disk, drive, current.Id, options, options.Name ?? current.Name, [], progress);
        }

        DriveCheck.VerifyForFormat(selected, drive, protectedDrives.Now());
        progress(new(PrepStage.Erasing));
        drive = Erase(disk, selected, drive);
        try
        {
            var (volume, warnings) = MakeVolume(disk, drive, format, newName, freeLetters);
            return SetUp(disk, drive, volume, options, newName, warnings, progress);
        }
        catch (Exception e) { throw NotFinished(e); }
    }

    /// <summary>Gives a letter to one volume, or to each that has none. Fails only when none could get one.</summary>
    public void Mount(Drive selected, VolumeId? only, ImmutableArray<char> freeLetters)
    {
        using var disk = disks.Open(selected.Id);
        var drive = disks.Read(selected.Id) ?? throw new PrepException(PrepError.DriveChanged);
        DriveCheck.Verify(selected, drive, protectedDrives.Now());
        MustHaveStayed();
        var waiting = drive.Volumes.Where(v => !v.IsMounted && (only is null || v.Id == only)).ToList();
        if (waiting.Count == 0) return;
        // With a letter, Windows would offer to format a volume it can't read.
        var mountable = waiting.Where(v => v.CanHaveLetter).ToList();
        if (mountable.Count == 0) throw new PrepException(PrepError.Failed, "Windows can’t read it");
        PrepException? failure = null;
        var mounted = 0;
        foreach (var volume in mountable)
            try { GiveLetter(disk, volume.Id, null, freeLetters); mounted++; }
            catch (PrepException e) { failure = e; }
        if (mounted == 0 && failure is not null) throw failure;
    }

    /// <summary>Ejects the card and leaves its reader.</summary>
    public void EjectCard(Drive selected)
    {
        using var disk = disks.Open(selected.Id);
        var drive = disks.Read(selected.Id) ?? throw new PrepException(PrepError.DriveChanged);
        DriveCheck.VerifyForEject(selected, drive, protectedDrives.Now());
        MustHaveStayed();
        disk.EjectCard();
    }

    /// <summary>Leaves a drive without partitions, or throws. "Not finished" when it may have changed.</summary>
    /// <returns>The drive as it was right before.</returns>
    Drive Erase(IDisk disk, Drive selected, Drive drive)
    {
        for (var attempt = 1; ; attempt++)
        {
            using (disk.LockVolumes(out var waited))
                if (!waited) { EraseLocked(disk, drive); return drive; }
            // Whatever was using it may just have finished copying. So look again, with nothing locked.
            if (attempt == 3) throw new PrepException(PrepError.InUse, log: "Something uses it again and again");
            disk.StillThere();
            drive = disks.Read(selected.Id) ?? throw new PrepException(PrepError.DriveChanged);
            DriveCheck.VerifyForFormat(selected, drive, protectedDrives.Now());
        }
    }

    void EraseLocked(IDisk disk, Drive drive)
    {
        // Locking can take a while. The list is what counts at this very moment.
        var list = protectedDrives.Now();
        if (list.IsUnreadable) throw new PrepException(PrepError.ListUnreadable);
        if (list.Covers(drive)) throw new PrepException(PrepError.Protected);
        MustHaveStayed();
        disk.StillThere();
        var before = disk.Layout();
        if (before.Style == PartitionStyle.None) return;
        try
        {
            disk.Clear();
            // Windows can say it worked and leave the drive as it was.
            if (HasPartitions(disk.Layout())) disk.RemovePartitions();
            if (HasPartitions(disk.Layout())) throw new PrepException(PrepError.Failed, "Windows didn’t erase it", "Partitions are still there");
        }
        catch (Exception e)
        {
            throw IsAsBefore(disk, before) ? e as PrepException ?? new PrepException(PrepError.Failed, log: e.ToString()) : NotFinished(e);
        }
    }

    static bool HasPartitions(RawDisk layout) => layout.Partitions.Any(p => p.Offset > 0 && !DriveMapper.IsReserved(p));

    static bool IsAsBefore(IDisk disk, RawDisk before)
    {
        try { return disk.Layout() is var now && now.Style == before.Style && now.MbrSignature == before.MbrSignature && now.Partitions.SequenceEqual(before.Partitions); }
        catch (Exception) { return false; }
    }

    (VolumeId Volume, List<string> Warnings) MakeVolume(IDisk disk, Drive drive, DiskFormat format, string name, ImmutableArray<char> freeLetters)
    {
        disk.StillThere();
        disk.MakeGpt();
        disk.StillThere();
        var volume = disk.CreatePartition();
        FormatVolume(disk, volume, format, name);
        disk.StillThere();
        GiveLetter(disk, volume, drive.Volumes.OrderByDescending(v => v.Size).Select(v => v.Letter).FirstOrDefault(l => l is not null), freeLetters);
        var warnings = new List<string>();
        try { disk.AllowLetter(volume); } catch (PrepException) { warnings.Add("No drive letter on other PCs"); }
        return (volume, warnings);
    }

    /// <summary>Windows sometimes rejects a newly created partition at first, so formatting is retried. The partition is still empty.</summary>
    void FormatVolume(IDisk disk, VolumeId volume, DiskFormat format, string name)
    {
        for (var attempt = 1; ; attempt++)
        {
            disk.StillThere();
            try { disk.Format(volume, format, name); return; }
            catch (PrepException e) when (attempt < 3 && e.Error is PrepError.Failed or PrepError.InUse) { Thread.Sleep(2 * Pause); }
        }
    }

    static void GiveLetter(IDisk disk, VolumeId volume, char? before, ImmutableArray<char> freeLetters)
    {
        foreach (var letter in freeLetters.OrderBy(l => l != before))
        {
            disk.StillThere();
            if (disk.Letter(volume) is not null || disk.GiveLetter(volume, letter)) return;
        }
        if (disk.Letter(volume) is null) throw new PrepException(PrepError.NoFreeLetter);
    }

    PrepResult SetUp(IDisk disk, Drive drive, VolumeId volume, PrepOptions options, string name, List<string> warnings, Action<PrepStep> progress)
    {
        var isNtfs = options.Format is { } format ? format == DiskFormat.Ntfs : drive.Volumes.Any(v => v.Id == volume && v.Filesystem == "NTFS");
        var log = "";
        if (options.IndexingOff && isNtfs)
        {
            progress(new(PrepStage.Indexing));
            disk.StillThere();
            try { disk.TurnIndexingOff(volume); } catch (PrepException e) { log = e.Log; }   // reading it back tells
        }
        if (!options.Folders.IsEmpty)
        {
            progress(new(PrepStage.Folders));
            disk.StillThere();
            disk.CreateFolders(volume, options.Folders);
        }
        progress(new(PrepStage.Verifying));
        disk.StillThere();
        if (Find(drive.Id, volume) is not var (now, made)) return new(name, ["Couldn’t check the drive"]);
        disk.StillThere();
        if (options.Format is { } wanted)
        {
            if (made.Filesystem != wanted.Label()) warnings.Add($"Format is {made.Filesystem}");
        }
        if (options.Name is not null && !(made.Filesystem == "NTFS" ? made.Name == name : made.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            warnings.Add($"Name is {(made.Name.Length == 0 ? "missing" : made.Name)}");
        if (options.IndexingOff && isNtfs && made.IndexingOff != true) warnings.Add("Indexing is still on");
        var missing = options.Folders.IsEmpty ? 0 : disk.MissingFolders(volume, options.Folders);
        if (missing > 0) warnings.Add(missing == 1 ? "A folder is missing" : $"{missing} folders are missing");
        return new(made.Name, [.. warnings], options.Format is null ? null : now);
    }

    /// <summary>After a change, the volume can take a short time to become readable.</summary>
    (Drive, Volume)? Find(string id, VolumeId volume)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if (attempt > 0) Thread.Sleep(Pause);
            if (disks.Read(id) is { } now && now.Volumes.FirstOrDefault(v => v.Id == volume) is { IsMounted: true, UsedBytes: not null } found) return (now, found);
        }
        return null;
    }

    static void CheckName(string name, DiskFormat? format)
    {
        if (Names.Problem(name, format) is { } problem) throw new PrepException(PrepError.BadName, problem);
    }

    static PrepException NotFinished(Exception e) => e is PrepException known
        ? known.Error == PrepError.NotFinished ? known : new(PrepError.NotFinished, known.Message, known.Log)
        : new(PrepError.NotFinished, log: e.ToString());
}
