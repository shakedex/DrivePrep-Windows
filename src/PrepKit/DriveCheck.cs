namespace PrepKit;

/// <summary>The check before every action: is this still the drive the user selected, and may it be touched?</summary>
public static class DriveCheck
{
    public static void Verify(Drive selected, Drive now, ProtectedDrives.Snapshot list)
    {
        CanAnswer(now);
        if (now.State == DriveState.Offline) throw new PrepException(PrepError.Offline);
        if (now.State == DriveState.ReadOnly) throw new PrepException(PrepError.ReadOnly);
        IsSelectedAndFree(selected, now, list);
    }

    /// <summary>A drive that is offline or read-only can still be ejected.</summary>
    public static void VerifyForEject(Drive selected, Drive now, ProtectedDrives.Snapshot list)
    {
        CanAnswer(now);
        IsSelectedAndFree(selected, now, list);
    }

    /// <summary>The user agreed to lose what they were shown, not what was copied on since.</summary>
    public static void VerifyForFormat(Drive selected, Drive now, ProtectedDrives.Snapshot list)
    {
        Verify(selected, now, list);
        var shownAsUnread = selected.Volumes.Where(v => v.UsedBytes is null).Select(v => v.Id).ToHashSet();
        // The helper may look into a volume that the window may not. It was shown as "No access", and that hasn't changed.
        var used = now.Volumes.Where(v => !WasDenied(selected, v)).Sum(v => v.UsedBytes ?? Bytes.Zero);
        if (used > selected.UsedBytes + Drive.EmptyLimit
            || (!selected.HasUnread && now.HasUnread)
            || now.Volumes.Any(v => v.UsedBytes is null && !shownAsUnread.Contains(v.Id))
            || (selected.IsFullyRead && !now.IsFullyRead))
            throw new PrepException(PrepError.MoreThanShown);
    }

    static bool WasDenied(Drive selected, Volume volume) => selected.Volumes.Any(v => v.IsDenied && v.Id == volume.Id);

    static void CanAnswer(Drive now)
    {
        if (now.State is DriveState.NotResponding or DriveState.CannotBeRead) throw new PrepException(PrepError.NotFullyRead);
    }

    static void IsSelectedAndFree(Drive selected, Drive now, ProtectedDrives.Snapshot list)
    {
        if (!selected.IsSameDevice(now)) throw new PrepException(PrepError.DriveChanged);
        // Two drives of the same model look alike, and some even share a serial. Their volumes still differ.
        var match = DriveIdentity.Of(selected).Match(DriveIdentity.Of(now));
        var bothBlank = selected.Ids.IsEmpty && now.Ids.IsEmpty;
        // Nothing but the volume to know it by, and only the helper may read that.
        var onlySeenNow = selected.Ids.IsEmpty && now.Volumes.Any(v => WasDenied(selected, v));
        if (match == Match.Different || (match != Match.Same && !bothBlank && !onlySeenNow)) throw new PrepException(PrepError.DriveChanged);
        if (list.IsUnreadable) throw new PrepException(PrepError.ListUnreadable);
        if (list.Covers(now)) throw new PrepException(PrepError.Protected);
    }
}
