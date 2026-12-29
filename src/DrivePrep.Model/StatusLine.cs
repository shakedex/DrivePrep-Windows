namespace DrivePrep;

/// <summary>Colour, only when it means something.</summary>
public enum Tone { Plain, Sub, Good, Warn, Bad }
public enum StatusIcon { None, Lock, Drive, Eject, Trash, Check, Good, Warn, Bad, NoAccess }
/// <summary>The button in the Status column.</summary>
public enum RowAction { None, Mount, RemoveLeftover }

/// <param name="Detail">The second line.</param>
/// <param name="Hover">All of it.</param>
public sealed record StatusLine(string Words, Tone Tone, StatusIcon Icon = StatusIcon.None, string Detail = "", string Hover = "",
    RowAction Action = RowAction.None, bool IsActionOn = true);

public readonly record struct ShownSpeed(double? MBps, bool IsLive);

public sealed partial class DriveItem
{
    /// <summary>The Status column with its look. Progress is separate.</summary>
    public StatusLine? Status
    {
        get
        {
            if (StatusWords is not { } words) return null;
            if (IsProtected) return new(words, Tone.Plain, StatusIcon.Lock, Hover: Trouble?.Detail ?? "");
            if (MountsAll) return new(words, Tone.Sub, StatusIcon.Drive);
            if (IsEjecting) return new(words, Tone.Sub, StatusIcon.Eject);
            if (IsRemovingLeftover) return new(words, Tone.Sub, StatusIcon.Trash);
            if (IsWorking) return new(words, Tone.Plain);
            var action = CanMount && !Drive.IsMounted ? RowAction.Mount
                : LeftoverBytes is not null && CanFormat ? RowAction.RemoveLeftover : RowAction.None;
            if (Trouble is { } trouble) return new(words, Tone.Bad, StatusIcon.Bad, trouble.Detail, trouble.Detail, action);
            if (Drive.State != DriveState.Ok) return new(words, Tone.Warn, StatusIcon.Warn);
            if (Drive.Volumes.Any(v => v.IsLocked)) return new(words, Tone.Warn, StatusIcon.Lock);
            if (HasUnmounted && !Drive.IsMounted) return new(words, Tone.Sub, Action: action);
            if (Stage is Stage.Done done)
                return done.Warnings.IsEmpty ? new(words, Tone.Good, StatusIcon.Good, Action: action)
                    : new(words, Tone.Warn, StatusIcon.Warn, Hover: string.Join('\n', done.Warnings), Action: action);
            if (Drive.Volumes.Any(v => v.IsDenied)) return new(words, Tone.Warn, StatusIcon.NoAccess);
            return new(words, Tone.Sub, Hover: "Left over from a speed test", Action: action);
        }
    }

    /// <summary>The whole drive is being mounted, not one of its volumes.</summary>
    bool MountsAll => IsMounting && MountingVolume is null;

    /// <summary>The Status column of one volume, on a drive with several.</summary>
    public StatusLine StatusOf(Volume volume)
    {
        if (volume.IsLocked) return new("BitLocker locked", Tone.Warn, StatusIcon.Lock);
        if (volume.IsDenied) return new("No access", Tone.Warn, StatusIcon.NoAccess);
        if (volume.IsMounted) return new("Mounted", Tone.Sub, StatusIcon.Check);
        if (IsMounting && volume.CanHaveLetter && (MountingVolume is null || MountingVolume == volume.Id)) return new("Mounting", Tone.Sub);
        // When nothing on the drive is mounted, the button is on the line of the drive.
        var canMount = volume.CanHaveLetter && Drive.IsMounted && !IsProtected && Drive.State == DriveState.Ok;
        return new("Not mounted", Tone.Sub, Action: canMount ? RowAction.Mount : RowAction.None, IsActionOn: !IsBusy);
    }

    /// <summary>From 0 to 1.</summary>
    public double Fullness => Drive.Size <= Bytes.Zero ? 0 : Math.Clamp(Drive.UsedBytes / Drive.Size, 0, 1);

    public ShownSpeed WriteNow => Trace is { } trace
        ? trace.IsReading ? new(trace.WriteAverage, false) : new(trace.Now, trace.Now is not null)
        : new(Speed?.WriteMBps, false);

    public ShownSpeed ReadNow => Trace is { } trace
        ? new(trace.IsReading ? trace.Now : null, trace.IsReading && trace.Now is not null)
        : new(Speed?.ReadMBps, false);

    /// <summary>"9 sec". The last few seconds aren't worth counting.</summary>
    public string? TimeLeft => Trace?.SecondsLeft is { } left and > 5 ? TimeText.For(left) : null;
}

public static class VolumeWords
{
    public static string UsedWords(this Volume volume)
    {
        var size = ByteText.For(volume.Size);
        if (volume.UsedBytes is not { } used) return $"Unread, {size}";
        if (volume.FileBytes > Drive.EmptyLimit) return $"{ByteText.For(used)} of {size}";
        return volume.IsDenied ? $"Unread, {size}" : $"Empty, {size}";
    }
}

public static class TimeText
{
    /// <summary>"12 sec", "4 min", "1 hr, 20 min"</summary>
    public static string For(double seconds)
    {
        if (seconds < 59.5) return $"{Math.Round(seconds):0} sec";
        var minutes = Math.Max(1, (long)Math.Round(seconds / 60));
        return minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} hr" : $"{minutes / 60} hr, {minutes % 60} min";
    }
}
