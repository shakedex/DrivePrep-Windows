using System.Collections.Immutable;

namespace PrepKit;

/// <summary>What the window does to a drive by itself, because it needs no permission. The same checks come first.</summary>
public sealed class DriveWork(IDriveSource source, ProtectedDrives protectedDrives)
{
    Drive Checked(Drive selected, Action<Drive, Drive, ProtectedDrives.Snapshot> verify)
    {
        var now = source.Read(selected.Id) ?? throw new PrepException(PrepError.DriveChanged);
        verify(selected, now, protectedDrives.Now());
        if (!source.StayedConnected(selected)) throw new PrepException(PrepError.DriveChanged, log: "It was unplugged");
        return now;
    }

    /// <summary>The volume to work on. Always addressed by its ID: a letter can pass to another drive.</summary>
    Volume Usable(Drive selected)
    {
        var volume = Checked(selected, DriveCheck.Verify).MainVolume;
        if (volume is not { IsMounted: true }) throw new PrepException(PrepError.NotMounted);
        if (volume.Id != selected.MainVolume?.Id) throw new PrepException(PrepError.DriveChanged, log: "Another volume is the largest now");
        if (volume.IsDenied) throw new PrepException(PrepError.NoAccess);
        return volume.Writable ? volume : throw new PrepException(PrepError.ReadOnly);
    }

    public PrepResult AddFolders(Drive selected, ImmutableArray<string> folders, Action<PrepStep> progress)
    {
        progress(new(PrepStage.Checking));
        FolderTree.Check(folders);
        var volume = Usable(selected);
        progress(new(PrepStage.Folders));
        try { FolderTree.Create(folders, volume.Id.Root); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, "Couldn’t make the folders", e.Message); }
        progress(new(PrepStage.Verifying));
        var missing = folders.Count(f => !Directory.Exists(Path.Combine(volume.Id.Root, f)));
        return new(volume.Name, missing switch { 0 => [], 1 => ["A folder is missing"], _ => [$"{missing} folders are missing"] });
    }

    public SpeedResult TestSpeed(Drive selected, Bytes size, Action<PrepStep> progress, CancellationToken stop)
    {
        progress(new(PrepStage.Checking));
        return SpeedTest.Run(Usable(selected).Id.Root, size, progress, stop);
    }

    /// <summary>Only on the volumes where the user was shown one.</summary>
    public void RemoveLeftover(Drive selected)
    {
        var now = Checked(selected, DriveCheck.Verify);
        foreach (var volume in selected.Volumes.Where(v => v.LeftoverBytes is not null))
            if (now.Volumes.Any(v => v.Id == volume.Id && v.IsMounted)) SpeedTest.RemoveLeftover(volume.Id.Root);
    }

    /// <summary>True when the drive is a card that has to be ejected by the helper, so that its reader stays.</summary>
    public bool CheckEject(IReadOnlyList<Drive> onOneDevice)
    {
        foreach (var drive in onOneDevice) Checked(drive, DriveCheck.VerifyForEject);
        if (onOneDevice.All(source.IsCard)) return true;
        // One may have been plugged in, or not be shown at all.
        var selected = onOneDevice.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!source.OnSameDevice(onOneDevice[0]).All(selected.Contains)) throw new PrepException(PrepError.InUse, "Another drive is on the same device");
        return false;
    }

    public void Eject(IReadOnlyList<Drive> onOneDevice)
    {
        CheckEject(onOneDevice);
        source.Eject(onOneDevice[0]);
    }
}
