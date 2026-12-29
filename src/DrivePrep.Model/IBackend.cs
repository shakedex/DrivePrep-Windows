namespace DrivePrep;

/// <summary><paramref name="Drive"/> is the drive as the user saw it.</summary>
public sealed record PrepOrder(Drive Drive, PrepOptions Options);

/// <summary>One volume, or everything on the drive that isn't mounted.</summary>
public sealed record MountOrder(Drive Drive, VolumeId? Volume);

public abstract record Outcome
{
    public sealed record Done(PrepResult Result) : Outcome;
    public sealed record Failed(PrepException Error) : Outcome;
    /// <summary>The user declined the permission prompt. Nothing was changed.</summary>
    public sealed record Declined : Outcome;
}

/// <summary>A step on one drive, or how its order ended.</summary>
public sealed record JobEvent(string DriveId, PrepStep? Step = null, Outcome? End = null);

/// <summary>What the window needs from the outside world.</summary>
public interface IBackend
{
    /// <summary>The drives never to touch. The same list that is checked before every action.</summary>
    ProtectedDrives Protected { get; }
    /// <summary>A drive or volume came or went. Raised on any thread.</summary>
    event Action? DrivesChanged;
    /// <summary>Null when the drives could not be read.</summary>
    Task<IReadOnlyList<Drive>?> Drives();
    /// <summary>By volume. Free space, letter and name can change without Windows telling anyone.</summary>
    Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives);
    /// <summary>What is in each reader or stick, by drive. Windows doesn't tell when a card is put in.</summary>
    Task<IReadOnlyDictionary<string, Medium>> Media();
    /// <summary>One call for each action, so Windows asks for permission once.</summary>
    IAsyncEnumerable<JobEvent> Prepare(IReadOnlyList<PrepOrder> orders);
    IAsyncEnumerable<JobEvent> Mount(IReadOnlyList<MountOrder> orders);
    Task<SpeedResult> SpeedTest(Drive drive, Bytes size, Action<PrepStep> progress, CancellationToken stop);
    Task RemoveLeftover(Drive drive);
    /// <summary>Windows ejects a device with every drive on it.</summary>
    Task Eject(IReadOnlyList<Drive> onOneDevice);
}
