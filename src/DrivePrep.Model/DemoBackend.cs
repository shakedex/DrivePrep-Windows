using System.Threading.Channels;

namespace DrivePrep;

/// <summary>Simulated drives for the demo (DRIVEPREP_DEMO=1). Accesses no real drive.</summary>
public sealed class DemoBackend : IBackend, IDisposable
{
    static readonly Bytes GB = Bytes.GB, TB = Bytes.TB;
    const long Gbit = 1_000_000_000;

    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("driveprep-demo-");
    readonly List<Drive> list =
    [
        Demo(1, "SanDisk Extreme 55AE", 2 * TB, 10 * Gbit, "3801", new Volume(new("demo1-1"), "Untitled", 'E', "exFAT", 2 * TB, 4 * Bytes.MB, true)),
        Demo(2, "Samsung PSSD T7 Shield", 4 * TB, 480_000_000, "4417P",
            new Volume(new("demo2-1"), "PROD_A", 'F', "NTFS", 4 * TB, 812 * GB, true) { IndexingOff = false }),
        Demo(3, "LaCie Rugged SSD Pro", 1 * TB, null, "3803",
            new Volume(new("demo3-1"), "MASTER_B", 'G', "NTFS", 1 * TB, 20 * GB, true) { IndexingOff = true, LeftoverBytes = 20 * GB }),
        Demo(4, "Crucial X9 Pro", 2 * TB, 10 * Gbit, "3804"),
        // A drive with an unmounted second volume that can't be ejected because it is in use.
        Demo(5, "G-DRIVE SSD", 2 * TB, 5 * Gbit, "3805",
            new Volume(new("demo5-1"), "SHUTTLE", 'H', "exFAT", 1500 * GB, 640 * GB, true),
            new Volume(new("demo5-2"), "BACKUP", null, "NTFS", 500 * GB, null, false)),
        Demo(6, "Samsung Portable SSD T9", 4 * TB, 20 * Gbit, "3806",
            new Volume(new("demo6-1"), "", 'I', "BitLocker", 4 * TB, null, false) { IsLocked = true }),
        Demo(7, "Samsung PSSD T7 Shield", 4 * TB, 10 * Gbit, "2093K",
            new Volume(new("demo7-1"), "MY_FILES", 'J', "NTFS", 4 * TB, 2700 * GB, true) { IndexingOff = false }),
        // Formatted on a Mac. Windows can't read it, and it must not look blank.
        Demo(8, "WD My Passport", 2 * TB, 5 * Gbit, "3808", new Volume(new("demo8-1"), "", null, "APFS", 2 * TB, null, false) { CanHaveLetter = false }),
    ];

    static Drive Demo(int n, string model, Bytes size, long? bits, string serial, params Volume[] volumes) =>
        new("demo" + n, model, size, bits is null ? "NVMe" : "USB",
            new Link(bits, Thunderbolt: bits is null, Serial: "S6WZNS0T10" + serial), [.. volumes]) { Ids = ["demo-id-" + n] };

    public DemoBackend()
    {
        // Uses a temporary list, never the real one.
        Protected = new ProtectedDrives(Path.Combine(folder.FullName, "protected-drives.json"));
        Protected.Protect(list[6]);   // shows the protected state
    }

    public ProtectedDrives Protected { get; }
    public event Action? DrivesChanged { add { } remove { } }

    public void Dispose()
    {
        try { folder.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public Task<IReadOnlyList<Drive>?> Drives() => Task.FromResult<IReadOnlyList<Drive>?>([.. list]);

    public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives) =>
        Task.FromResult<IReadOnlyDictionary<VolumeId, VolumeGlance>>(new Dictionary<VolumeId, VolumeGlance>());

    public Task<IReadOnlyDictionary<string, Medium>> Media() => Task.FromResult<IReadOnlyDictionary<string, Medium>>(new Dictionary<string, Medium>());

    public IAsyncEnumerable<JobEvent> Prepare(IReadOnlyList<PrepOrder> orders)
    {
        var events = Channel.CreateUnbounded<JobEvent>();
        _ = All();
        return events.Reader.ReadAllAsync();

        async Task All()
        {
            await Task.WhenAll(orders.Select(o => Prepare(o, step => events.Writer.TryWrite(new(o.Drive.Id, step)),
                end => events.Writer.TryWrite(new(o.Drive.Id, End: end)))));
            events.Writer.Complete();
        }
    }

    async Task Prepare(PrepOrder order, Action<PrepStep> step, Action<Outcome> end)
    {
        var (id, options) = (order.Drive.Id, order.Options);
        step(new(PrepStage.Checking));
        await Task.Delay(400);
        if (options.Format is { } format)
        {
            step(new(PrepStage.Erasing));
            await Task.Delay(2000);
            var letter = order.Drive.Volumes.Select(v => v.Letter).FirstOrDefault(l => l is not null) ?? NextLetter();
            Update(id, d => d with
            {
                Volumes = [new(new(id + "-1"), options.Name ?? "", letter, format.Label(), d.Size, Bytes.Zero, true)
                    { IndexingOff = format == DiskFormat.Ntfs ? false : null }],
            });
        }
        else if (options.Name is { } name)
        {
            step(new(PrepStage.Renaming));
            UpdateMain(id, v => v with { Name = name });
        }
        if (options.IndexingOff)
        {
            step(new(PrepStage.Indexing));
            await Task.Delay(500);
            UpdateMain(id, v => v with { IndexingOff = true });
        }
        if (!options.Folders.IsEmpty) { step(new(PrepStage.Folders)); await Task.Delay(400); }
        step(new(PrepStage.Verifying));
        await Task.Delay(700);
        end(new Outcome.Done(new(options.Name ?? order.Drive.MainVolume?.Name ?? "", [])));
    }

    public async IAsyncEnumerable<JobEvent> Mount(IReadOnlyList<MountOrder> orders)
    {
        await Task.Delay(900);
        foreach (var order in orders)
        {
            Update(order.Drive.Id, d => d with
            {
                Volumes = [.. d.Volumes.Select(v => v.IsMounted || !v.CanHaveLetter || (order.Volume is { } one && one != v.Id) ? v
                    : v with { Letter = NextLetter(), UsedBytes = 120 * GB, Writable = true, IndexingOff = false })],
            });
            yield return new(order.Drive.Id, End: new Outcome.Done(new("", [])));
        }
    }

    public async Task<SpeedResult> SpeedTest(Drive drive, Bytes size, Action<PrepStep> progress, CancellationToken stop)
    {
        foreach (var (stage, pause) in new[] { (PrepStage.Writing, drive.IsSlowLink ? 300 : 108), (PrepStage.Reading, drive.IsSlowLink ? 280 : 100) })
            for (var percent = 0; percent <= 100; percent += 2)
            {
                progress(new(stage, percent / 100.0));
                await Task.Delay(pause, stop);
            }
        static ImmutableArray<double> Steady(double pace, int count = 100) => [.. Enumerable.Range(0, count).Select(n => pace + n * 37 % 23 - 11)];
        var slice = size / 100;
        if (drive.IsSlowLink) return new(38, 41, Steady(38), slice);
        if (drive.Link?.Thunderbolt == true) return new(2140, 2480, Steady(2140), slice);
        // A long test shows the drop a real portable SSD has once its cache is full.
        return size >= 100 * GB ? new(372, 987, [.. Steady(930, 46), .. Steady(240, 54)], slice) : new(912, 987, Steady(912), slice);
    }

    public async Task RemoveLeftover(Drive drive)
    {
        await Task.Delay(400);
        Update(drive.Id, d => d with
        {
            Volumes = [.. d.Volumes.Select(v => v with { UsedBytes = v.UsedBytes - (v.LeftoverBytes ?? Bytes.Zero), LeftoverBytes = null })],
        });
    }

    public async Task Eject(IReadOnlyList<Drive> onOneDevice)
    {
        await Task.Delay(500);
        if (onOneDevice.Any(d => d.Id == "demo5")) throw new PrepException(PrepError.InUse);
        list.RemoveAll(d => onOneDevice.Any(e => e.Id == d.Id));
    }

    char NextLetter() => Enumerable.Range('E', 'Z' - 'E' + 1).Select(n => (char)n)
        .First(l => !list.SelectMany(d => d.Volumes).Any(v => v.Letter == l));

    void Update(string id, Func<Drive, Drive> change)
    {
        var index = list.FindIndex(d => d.Id == id);
        if (index >= 0) list[index] = change(list[index]);
    }

    void UpdateMain(string id, Func<Volume, Volume> change) =>
        Update(id, d => d with { Volumes = [.. d.Volumes.Select(v => v == d.MainVolume ? change(v) : v)] });
}
