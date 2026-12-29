using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace DrivePrep.Tests;

/// <summary>A simulated computer that records every operation that would reach a drive.</summary>
sealed class FakeBackend : IBackend, IDisposable
{
    readonly TemporaryFolder folder = new();

    public FakeBackend(params Drive[] drives)
    {
        Plugged = [.. drives];
        Protected = new ProtectedDrives(folder.File("protected-drives.json"));
    }

    public List<Drive> Plugged;
    public bool CannotRead;
    public Dictionary<string, Medium> Readers = [];
    public int Looks;
    public ProtectedDrives Protected { get; }
    /// <summary>One entry for every call that would have touched a drive.</summary>
    public readonly List<string> Calls = [];
    public readonly List<IReadOnlyList<PrepOrder>> Orders = [];
    public TimeSpan Delay = TimeSpan.Zero;
    /// <summary>A speed test then runs until it is stopped.</summary>
    public bool TestNeverEnds;
    readonly TaskCompletionSource testBegan = new();
    public Task TestBegan => testBegan.Task;
    public Exception? EjectFails { get; set; }
    public Exception? MountFails { get; set; }
    public Exception? TestFails { get; set; }
    /// <summary>What happens to one order. The usual: the steps, and then it is done.</summary>
    public Func<PrepOrder, ChannelWriter<JobEvent>, Task>? Prepares { get; set; }
    public SpeedResult Result { get; init; } = new(1, 1, [], Bytes.Zero);
    public event Action? DrivesChanged;

    public void Tell() => DrivesChanged?.Invoke();
    public void Dispose() => folder.Dispose();

    public void Edit(int index, Func<Volume, Volume> change) =>
        Plugged[index] = Plugged[index] with { Volumes = [.. Plugged[index].Volumes.Select(change)] };

    public void Copy(long bytes) => Edit(0, v => v with { UsedBytes = v.UsedBytes + new Bytes(bytes), HoldsNoFiles = false });

    public Task<IReadOnlyDictionary<string, Medium>> Media() => Task.FromResult<IReadOnlyDictionary<string, Medium>>(new Dictionary<string, Medium>(Readers));

    public async Task<IReadOnlyList<Drive>?> Drives() { Looks++; await Task.Yield(); return CannotRead ? null : [.. Plugged]; }

    public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives) =>
        Task.FromResult<IReadOnlyDictionary<VolumeId, VolumeGlance>>(
            Plugged.SelectMany(d => d.Volumes).ToDictionary(v => v.Id, v => new VolumeGlance(v.UsedBytes is { } used ? v.Size - used : null, v.Letter, v.Name)));

    public async IAsyncEnumerable<JobEvent> Prepare(IReadOnlyList<PrepOrder> orders)
    {
        Orders.Add(orders);
        Calls.Add("prepare");
        var events = Channel.CreateUnbounded<JobEvent>();
        var all = Task.WhenAll(orders.Select(o => (Prepares ?? Usual)(o, events.Writer)));
        _ = all.ContinueWith(t => events.Writer.Complete(t.Exception?.InnerException), TaskScheduler.Default);
        await foreach (var next in events.Reader.ReadAllAsync()) yield return next;
    }

    public async Task Usual(PrepOrder order, ChannelWriter<JobEvent> events)
    {
        var id = order.Drive.Id;
        await events.WriteAsync(new(id, new(PrepStage.Checking)));
        if (order.Options.Format is not null) await events.WriteAsync(new(id, new(PrepStage.Erasing)));
        await Task.Delay(Delay);
        var index = Plugged.FindIndex(d => d.Id == id);
        if (order.Options.Format is { } format)
            Plugged[index] = Plugged[index] with
            {
                Ids = ["NEW-" + id],
                Volumes = [new(new("new-" + id), order.Options.Name ?? "", 'E', format.Label(), Plugged[index].Size, Bytes.Zero, true)],
            };
        else if (order.Options.Name is { } name) Edit(index, v => v with { Name = name });
        await events.WriteAsync(new(id, End: new Outcome.Done(new(order.Options.Name ?? "", []))));
    }

    public async IAsyncEnumerable<JobEvent> Mount(IReadOnlyList<MountOrder> orders)
    {
        Calls.Add("mount");
        await Task.Delay(Delay);
        foreach (var order in orders)
        {
            if (MountFails is PrepException error) { yield return new(order.Drive.Id, End: new Outcome.Failed(error)); continue; }
            if (MountFails is not null) throw MountFails;
            Edit(Plugged.FindIndex(d => d.Id == order.Drive.Id), v =>
                order.Volume is null || order.Volume == v.Id ? v with { Letter = 'M', UsedBytes = new(0), Writable = true } : v);
            yield return new(order.Drive.Id, End: new Outcome.Done(new("", [])));
        }
    }

    public async Task<SpeedResult> SpeedTest(Drive drive, Bytes size, Action<PrepStep> progress, CancellationToken stop)
    {
        Calls.Add("test");
        progress(new(PrepStage.Writing));
        testBegan.TrySetResult();
        await Task.Delay(TestNeverEnds ? Timeout.InfiniteTimeSpan : Delay, stop);
        Calls.Add("test ended");
        return TestFails is null ? Result : throw TestFails;
    }

    public async Task RemoveLeftover(Drive drive)
    {
        Calls.Add("remove");
        await Task.Delay(Delay);
        Edit(Plugged.FindIndex(d => d.Id == drive.Id), v => v with { LeftoverBytes = null });
    }

    public async Task Eject(IReadOnlyList<Drive> onOneDevice)
    {
        Calls.Add("eject " + string.Join("+", onOneDevice.Select(d => d.Id)));
        await Task.Delay(Delay);
        if (EjectFails is not null) throw EjectFails;
        Plugged.RemoveAll(d => onOneDevice.Any(e => e.Id == d.Id));
    }
}
