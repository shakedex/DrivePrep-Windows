using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace DrivePrep;

/// <summary>The real drives. What needs permission goes to the helper, with one question from Windows for each action.</summary>
public sealed class WindowsBackend(IDriveSource source, ProtectedDrives protectedDrives, IHelper helper) : IBackend
{
    readonly DriveWork work = new(source, protectedDrives);

    public ProtectedDrives Protected => protectedDrives;
    public event Action? DrivesChanged { add => source.Changed += value; remove => source.Changed -= value; }
    public Task<IReadOnlyList<Drive>?> Drives() => source.Drives();

    public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives) =>
        source.Glance(drives.SelectMany(d => d.Volumes));

    public Task<IReadOnlyDictionary<string, Medium>> Media() => source.Media();

    public IAsyncEnumerable<JobEvent> Prepare(IReadOnlyList<PrepOrder> orders)
    {
        static bool IsOnlyFolders(PrepOrder order) => order.Options is { Format: null, Name: null, IndexingOff: false };
        return Events(async tell =>
        {
            var alone = orders.Where(IsOnlyFolders).Select(o => Task.Run(() =>
            {
                Outcome end;
                try { end = new Outcome.Done(work.AddFolders(o.Drive, o.Options.Folders, step => tell(new(o.Drive.Id, step)))); }
                catch (PrepException e) { end = new Outcome.Failed(e); }
                tell(new(o.Drive.Id, End: end));
            }));
            var asked = orders.Where(o => !IsOnlyFolders(o)).Select(HelperOrder (o) => new HelperOrder.Prepare(o.Drive, o.Options, DriveLetters.For(o.Drive))).ToList();
            await Task.WhenAll([.. alone, Ask(asked, tell)]);
        });
    }

    public IAsyncEnumerable<JobEvent> Mount(IReadOnlyList<MountOrder> orders) =>
        Events(tell => Ask([.. orders.Select(HelperOrder (o) => new HelperOrder.Mount(o.Drive, o.Volume, DriveLetters.For(o.Drive)))], tell));

    async Task Ask(IReadOnlyList<HelperOrder> orders, Action<JobEvent> tell, bool asAdministrator = true)
    {
        if (orders.Count == 0) return;
        var wasStarted = await helper.Run([.. orders], asAdministrator, source.StayedConnected, news =>
        {
            if (news.Done?.After is { } after && orders.FirstOrDefault(o => o.Drive.Id == news.DriveId) is { } order) Follow(order.Drive, after);
            tell(new(news.DriveId, news.Step, news switch
            {
                { Done: { } result } => new Outcome.Done(result),
                { Failed: { } failure } => new Outcome.Failed(failure.Exception),
                _ => null,
            }));
        });
        if (!wasStarted) foreach (var order in orders) tell(new(order.Drive.Id, End: new Outcome.Declined()));
    }

    /// <summary>
    /// A format gives a drive new IDs. One that was unprotected manually stays so. Done here and not by the helper: with administrator
    /// rights nothing is written into a folder that anyone may change.
    /// </summary>
    void Follow(Drive before, Drive after)
    {
        try { protectedDrives.Follow(before, after); } catch (PrepException) { }   // then it is only protected again
    }

    /// <summary>What the work tells, as it happens. An error in the work itself comes last.</summary>
    static async IAsyncEnumerable<JobEvent> Events(Func<Action<JobEvent>, Task> work, [EnumeratorCancellation] CancellationToken stop = default)
    {
        var events = Channel.CreateUnbounded<JobEvent>();
        _ = Task.Run(async () =>
        {
            try { await work(e => events.Writer.TryWrite(e)); events.Writer.Complete(); }
            catch (Exception e) { events.Writer.Complete(e); }
        }, CancellationToken.None);
        await foreach (var next in events.Reader.ReadAllAsync(stop)) yield return next;
    }

    public Task<SpeedResult> SpeedTest(Drive drive, Bytes size, Action<PrepStep> progress, CancellationToken stop) =>
        Task.Factory.StartNew(() => work.TestSpeed(drive, size, progress, stop), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    public Task RemoveLeftover(Drive drive) => Task.Run(() => work.RemoveLeftover(drive));

    public async Task Eject(IReadOnlyList<Drive> onOneDevice)
    {
        if (!await Task.Run(() => work.CheckEject(onOneDevice)))
        {
            await Task.Run(() => work.Eject(onOneDevice));
            return;
        }
        var ends = new Dictionary<string, Outcome>();
        await Ask([.. onOneDevice.Select(HelperOrder (d) => new HelperOrder.EjectCard(d))], e => { if (e.End is { } end) lock (ends) ends[e.DriveId] = end; }, asAdministrator: false);
        foreach (var drive in onOneDevice)
            if (ends.GetValueOrDefault(drive.Id) is not Outcome.Done and var end) throw end is Outcome.Failed(var error) ? error : new PrepException(PrepError.Failed, log: "The helper gave no answer");
    }
}
