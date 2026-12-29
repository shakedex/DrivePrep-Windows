using System.Text.RegularExpressions;

namespace DrivePrep;

/// <param name="Log">The step that failed and all that Windows said about it.</param>
public sealed record Trouble(string Title, string Detail = "", string Log = "")
{
    public static Trouble From(string title, Exception error) => error is PrepException known
        ? new(title, known.Message, known.Log)
        : new(title, error.Message, error.GetType().Name);
}

public abstract record Stage
{
    public static readonly Stage Rest = new Resting();

    public sealed record Resting : Stage;
    public sealed record Working(PrepStep Step) : Stage;
    public sealed record Done(string What, ImmutableArray<string> Warnings) : Stage;
}

/// <summary>One connected drive and what is happening to it.</summary>
public sealed partial class DriveItem(Drive drive) : Observable
{
    Drive drive = drive;
    string? draft, serialMark;
    VolumeId? mountingVolume;
    Stage stage = Stage.Rest;
    Trouble? trouble;
    SpeedResult? speed;
    SpeedTrace? trace;
    bool isProtected, isEjecting, isMounting, isRemovingLeftover;
    Task? renaming;

    /// <summary>Of this connection. A drive that was unplugged and comes back is a new line.</summary>
    public Guid Key { get; } = Guid.NewGuid();
    public Drive Drive { get => drive; set => Set(ref drive, value); }
    /// <summary>The name on its way to the drive.</summary>
    public string? Draft { get => draft; set => Set(ref draft, value); }
    public Stage Stage { get => stage; set => Set(ref stage, value); }
    public Trouble? Trouble { get => trouble; set => Set(ref trouble, value); }
    public SpeedResult? Speed { get => speed; set => Set(ref speed, value); }
    public SpeedTrace? Trace { get => trace; set => Set(ref trace, value); }
    /// <summary>On the list of drives never to touch.</summary>
    public bool IsProtected { get => isProtected; set => Set(ref isProtected, value); }
    /// <summary>The end of the serial number, while another drive of the same model and size is connected.</summary>
    public string? SerialMark { get => serialMark; set => Set(ref serialMark, value); }
    public bool IsEjecting { get => isEjecting; set => Set(ref isEjecting, value); }
    public bool IsMounting { get => isMounting; set => Set(ref isMounting, value); }
    public bool IsRemovingLeftover { get => isRemovingLeftover; set => Set(ref isRemovingLeftover, value); }
    /// <summary>The one being mounted, when it isn't the whole drive.</summary>
    public VolumeId? MountingVolume { get => mountingVolume; set => Set(ref mountingVolume, value); }
    internal Task? Renaming { get => renaming; set => Set(ref renaming, value); }
    internal CancellationTokenSource? Stopper { get; set; }

    /// <summary>
    /// Volumes that all changed mean another drive, or one formatted elsewhere: a new line, not selected.
    /// Unless the format is ours.
    /// </summary>
    public bool IsSame(Drive other) => Drive.IsSameDevice(other) && Drive.Session == other.Session
        && (IsWorking || Drive.Ids.IsEmpty || other.Ids.IsEmpty || Drive.Ids.Overlaps(other.Ids));

    // What can be done with it

    public bool IsWorking => Stage is Stage.Working;
    public bool IsBusy => IsWorking || IsEjecting || IsMounting || IsRemovingLeftover;
    public bool IsRenaming => Renaming is not null;
    /// <summary>Quitting now would cut something short.</summary>
    public bool IsUnfinished => IsBusy || IsRenaming;
    /// <summary>Not protected, at rest, and Windows can change it.</summary>
    public bool CanFormat => !IsProtected && !IsBusy && Drive.State == DriveState.Ok;
    /// <summary>One that is offline or read-only can still be protected and ejected.</summary>
    public bool CanLeave => !IsProtected && !IsBusy && Drive.State is DriveState.Ok or DriveState.Offline or DriveState.ReadOnly;
    /// <summary>Can be worked on as it is.</summary>
    public bool IsUsable => CanFormat && Volume is { IsMounted: true, Writable: true, IsDenied: false, IsLocked: false };
    public bool CanMount => CanFormat && HasUnmounted;
    /// <summary>An erase can't be interrupted; a speed test can.</summary>
    public bool CanStop => Stage is Stage.Working { Step.Stage: PrepStage.WaitingForSpeedTest or PrepStage.Writing or PrepStage.Reading };

    bool HasUnmounted => Drive.State == DriveState.Ok && Drive.Volumes.Any(v => !v.IsMounted && v.CanHaveLetter);

    // What it is

    public Volume? Volume => Drive.MainVolume;
    /// <summary>Every volume, when there is more than one. Mounted or not, each has its own line.</summary>
    public ImmutableArray<Volume> VolumeLines => Drive.Volumes.Length > 1 ? Drive.Volumes : [];
    public string VolumeName => Volume?.Name ?? "";
    public string Name => Draft ?? VolumeName;
    public string Title => Name.Length == 0 ? Drive.Model : Name;
    /// <summary>An erase takes the whole drive, so one volume's name would say too little.</summary>
    public string EraseTitle => VolumeLines.IsEmpty ? Title : Drive.Model;
    public string ModelWords => SerialMark is null ? Drive.Model : $"{Drive.Model} …{SerialMark}";
    public string FormatWords => Volume?.Filesystem ?? "None";
    /// <summary>What an interrupted speed test left on it.</summary>
    public Bytes? LeftoverBytes => Drive.Volumes.Any(v => v.LeftoverBytes is not null) ? Drive.Volumes.Sum(v => v.LeftoverBytes ?? Bytes.Zero) : null;

    /// <summary>Never "Empty" unless all of the drive was seen.</summary>
    public string UsedWords
    {
        get
        {
            var size = ByteText.For(Drive.Size);
            // With several volumes, each unread one says so on its own line.
            if (Drive.HasFiles)
                return ByteText.For(Drive.UsedBytes) + (Drive.HasUnread && VolumeLines.IsEmpty ? " + unread" : $" of {size}");
            if (Drive.IsEmpty) return $"Empty, {size}";
            return Drive.HoldsNoVolumes ? $"No volumes, {size}" : $"Unread, {size}";
        }
    }

    /// <summary>The Status column.</summary>
    public string? StatusWords
    {
        get
        {
            if (IsProtected) return Trouble?.Title ?? "Protected";
            if (MountsAll) return "Mounting";
            if (IsEjecting) return "Ejecting";
            if (IsRemovingLeftover) return "Removing";
            if (Stage is Stage.Working working) return Words(working.Step.Stage);
            if (Trouble is not null) return Trouble.Title;
            if (Drive.State != DriveState.Ok) return Words(Drive.State);
            if (Drive.Volumes.Any(v => v.IsLocked)) return "BitLocker locked";
            if (HasUnmounted && !Drive.IsMounted) return "Not mounted";
            if (Stage is Stage.Done done) return done.Warnings.FirstOrDefault() ?? done.What;
            if (Drive.Volumes.Any(v => v.IsDenied)) return "No access";
            return LeftoverBytes is { } bytes ? $"{ByteText.For(bytes)} test file" : null;
        }
    }

    static string Words(PrepStage stage) => stage switch
    {
        PrepStage.Checking => "Starting",
        PrepStage.Erasing => "Erasing",
        PrepStage.Renaming => "Renaming",
        PrepStage.Indexing => "Indexing off",
        PrepStage.Folders => "Folders",
        PrepStage.Verifying => "Checking",
        PrepStage.WaitingForSpeedTest => "Waiting",
        PrepStage.Writing => "Writing",
        _ => "Reading",
    };

    static string Words(DriveState state) => state switch
    {
        DriveState.Offline => "Offline",
        DriveState.ReadOnly => "Read-only",
        DriveState.NotResponding => "Not responding",
        _ => "Can’t be read",
    };

    /// <summary>The line as Narrator reads it.</summary>
    public string Spoken
    {
        get
        {
            var name = (Name.Length == 0 ? "No name" : Name) + (Volume?.Letter is { } letter ? $" ({letter}:)" : "");
            return string.Join(", ", new[] { name, ModelWords, UsedWords, Drive.Connection, StatusWords }.OfType<string>());
        }
    }

    // Work

    /// <summary>How far a speed test is, writing and reading together.</summary>
    public double? Progress => Stage switch
    {
        Stage.Working { Step: { Stage: PrepStage.Writing } step } => step.Fraction / 2,
        Stage.Working { Step: { Stage: PrepStage.Reading } step } => 0.5 + step.Fraction / 2,
        _ => null,
    };

    public void Advance(PrepStep step, DateTime at)
    {
        if (!IsWorking) return;
        // The test reports its own start; the drive may still be waiting its turn here.
        if (Trace is not null && step.Stage == PrepStage.Checking) return;
        if (step.Stage is PrepStage.Writing or PrepStage.Reading) Trace?.Add(step.Fraction, at, step.Stage == PrepStage.Reading);
        Stage = new Stage.Working(step);
    }

    /// <summary>The error report for Copy Details, without serial numbers or IDs. Null when there is no error.</summary>
    public string? Report(string appVersion, string windowsVersion)
    {
        var (what, log) = (Trouble, Stage) switch
        {
            ({ } trouble, _) => (new[] { trouble.Title, trouble.Detail }, trouble.Log),
            (_, Stage.Done done) => (done.Warnings.ToArray(), ""),
            _ => ([], ""),
        };
        what = [.. what.Where(w => w.Length > 0)];
        if (what.Length == 0) return null;
        var text = $"DrivePrep {appVersion}, Windows {windowsVersion}\n"
            + $"{Drive.Model}, {ByteText.For(Drive.Size)}, {(Volume is null ? "no format" : FormatWords)}, {Drive.Connection}\n"
            + string.Join('\n', what) + (log.Length == 0 ? "" : "\n\n" + log);
        text = DevicePath().Replace(text, "…");
        text = AnyId().Replace(text, "…");
        return Drive.Link?.Serial is { Length: > 0 } serial ? text.Replace(serial, "…", StringComparison.OrdinalIgnoreCase) : text;
    }

    [GeneratedRegex(@"\\\\\?\\[^\s,;""]+")]
    private static partial Regex DevicePath();

    // GUIDs, and the serial Windows gives a volume.
    [GeneratedRegex(@"\{?\b[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\b\}?|\b[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}\b")]
    private static partial Regex AnyId();
}
