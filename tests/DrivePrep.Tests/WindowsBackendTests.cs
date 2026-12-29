namespace DrivePrep.Tests;

/// <summary>The backend of the real app, with a simulated helper and simulated drives.</summary>
public sealed class WindowsBackendTests : IDisposable
{
    sealed class Source : IDriveSource
    {
        public Drive? Now;
        public bool Card;
        public int Ejected;
        public event Action? Changed { add { } remove { } }
        public Task<IReadOnlyList<Drive>?> Drives() => Task.FromResult<IReadOnlyList<Drive>?>([]);
        public Drive? Read(string id) => Now;
        public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IEnumerable<Volume> volumes) => Task.FromResult<IReadOnlyDictionary<VolumeId, VolumeGlance>>(new Dictionary<VolumeId, VolumeGlance>());
        public Task<IReadOnlyDictionary<string, Medium>> Media() => Task.FromResult<IReadOnlyDictionary<string, Medium>>(new Dictionary<string, Medium>());
        public bool StayedConnected(Drive drive) => true;
        public IReadOnlyList<string> OnSameDevice(Drive drive) => [drive.Id];
        public bool IsCard(Drive drive) => Card;
        public void Eject(Drive drive) => Ejected++;
    }

    sealed class Helper : IHelper
    {
        public List<(HelperOrder[] Orders, bool AsAdministrator)> Asked { get; } = [];
        public Func<HelperOrder, HelperNews?> Answer = o => new(o.Drive.Id, Done: new("", []));
        public bool SaysNo;
        public Task<bool> Run(ImmutableArray<HelperOrder> orders, bool asAdministrator, Func<Drive, bool> stayedConnected, Action<HelperNews> news)
        {
            Asked.Add(([.. orders], asAdministrator));
            if (SaysNo) return Task.FromResult(false);
            foreach (var order in orders) if (Answer(order) is { } answer) news(answer);
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task TheWindowNotesTheNewIdsOfADriveThatWasLetGo()
    {
        var after = drive with { Ids = ["gpt:NEW"] };
        backend.Protected.Protect(drive with { Ids = ["gpt:TWIN"] });
        backend.Protected.Unprotect(drive);
        Assert.True(backend.Protected.Now().Covers(after));
        helper.Answer = o => new(o.Drive.Id, Done: new("NEW", [], after));
        await All(backend.Prepare([new(drive, new(DiskFormat.ExFat, "NEW", false, []))]));
        Assert.False(backend.Protected.Now().Covers(after));
        Assert.True(backend.Protected.Now().Covers(drive with { Ids = ["gpt:TWIN"] }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardIsOnlyEjectedWhenTheHelperSaysSo(bool saysNo)
    {
        source.Card = true;
        helper.SaysNo = saysNo;
        helper.Answer = _ => null;
        await Assert.ThrowsAsync<PrepException>(() => backend.Eject([drive]));
    }

    readonly string folder = Directory.CreateTempSubdirectory("driveprep-test-").FullName;
    readonly Source source = new();
    readonly Helper helper = new();
    readonly WindowsBackend backend;
    readonly Drive drive;

    public WindowsBackendTests()
    {
        drive = new Drive("d", "T7", new(1000), "USB", new Link(Serial: "S1"), [new(new(Path.Combine(folder, "volume")), "A", 'E', "NTFS", new(900), new(5), true)]) { Ids = ["gpt:1"] };
        Directory.CreateDirectory(drive.Volumes[0].Id.Root);
        source.Now = drive;
        backend = new WindowsBackend(source, new ProtectedDrives(Path.Combine(folder, "protected.json")), helper);
    }
    public void Dispose() => Directory.Delete(folder, true);

    static async Task<List<JobEvent>> All(IAsyncEnumerable<JobEvent> events)
    {
        var all = new List<JobEvent>();
        await foreach (var next in events) all.Add(next);
        return all;
    }

    [Fact]
    public async Task OneClickAsksWindowsOnce()
    {
        var other = drive with { Id = "e" };
        var options = new PrepOptions(DiskFormat.ExFat, "NEW", false, []);
        var events = await All(backend.Prepare([new(drive, options), new(other, options)]));
        var (orders, asAdministrator) = Assert.Single(helper.Asked);
        Assert.True(asAdministrator);
        Assert.Equal(["d", "e"], orders.Select(o => o.Drive.Id));
        Assert.Equal('E', Assert.IsType<HelperOrder.Prepare>(orders[0]).Letters[0]);
        Assert.Equal(2, events.Count(e => e.End is Outcome.Done));
    }

    [Fact]
    public async Task FoldersAloneNeedNoPermission()
    {
        var events = await All(backend.Prepare([new(drive, new(null, null, false, ["Footage"]))]));
        Assert.Empty(helper.Asked);
        Assert.IsType<Outcome.Done>(events[^1].End);
        Assert.True(Directory.Exists(Path.Combine(drive.Volumes[0].Id.Root, "Footage")));
    }

    [Fact]
    public async Task SayingNoIsDeclinedForEveryDrive()
    {
        helper.SaysNo = true;
        Assert.IsType<Outcome.Declined>(Assert.Single(await All(backend.Prepare([new(drive, new(DiskFormat.ExFat, "NEW", false, []))]))).End);
        Assert.IsType<Outcome.Declined>(Assert.Single(await All(backend.Mount([new(drive, null)]))).End);
    }

    [Fact]
    public async Task AFailureKeepsItsReasonAndItsLog()
    {
        helper.Answer = o => new(o.Drive.Id, Failed: new(PrepError.InUse, "Still in use", "Locking"));
        var end = Assert.IsType<Outcome.Failed>(Assert.Single(await All(backend.Prepare([new(drive, new(null, "NEW", false, []))]))).End);
        Assert.Equal((PrepError.InUse, "Still in use", "Locking"), (end.Error.Error, end.Error.Message, end.Error.Log));
    }

    [Fact]
    public async Task ACrashedHelperIsNeverADoneDrive()
    {
        var list = new DriveList(new Answering(backend, drive), Storage.Demo, isDemo: false);
        await list.Look();
        helper.Answer = o => throw new PrepException(PrepError.Failed, log: "The helper stopped");
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.IsType<Stage.Resting>(list.Drives[0].Stage);
        Assert.NotNull(list.Drives[0].Trouble);
    }

    /// <summary>The backend under test, that also lists the drive.</summary>
    sealed class Answering(IBackend inner, Drive drive) : IBackend
    {
        public ProtectedDrives Protected => inner.Protected;
        public event Action? DrivesChanged { add { } remove { } }
        public Task<IReadOnlyList<Drive>?> Drives() => Task.FromResult<IReadOnlyList<Drive>?>([drive]);
        public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives) => inner.Glance(drives);
        public Task<IReadOnlyDictionary<string, Medium>> Media() => inner.Media();
        public IAsyncEnumerable<JobEvent> Prepare(IReadOnlyList<PrepOrder> orders) => inner.Prepare(orders);
        public IAsyncEnumerable<JobEvent> Mount(IReadOnlyList<MountOrder> orders) => inner.Mount(orders);
        public Task<SpeedResult> SpeedTest(Drive d, Bytes size, Action<PrepStep> progress, CancellationToken stop) => inner.SpeedTest(d, size, progress, stop);
        public Task RemoveLeftover(Drive d) => inner.RemoveLeftover(d);
        public Task Eject(IReadOnlyList<Drive> onOneDevice) => inner.Eject(onOneDevice);
    }

    [Fact]
    public async Task ACardIsEjectedByTheHelperWithoutAPrompt()
    {
        source.Card = true;
        await backend.Eject([drive]);
        var (orders, asAdministrator) = Assert.Single(helper.Asked);
        Assert.False(asAdministrator);
        Assert.IsType<HelperOrder.EjectCard>(Assert.Single(orders));
        Assert.Equal(0, source.Ejected);
        helper.Answer = o => new(o.Drive.Id, Failed: new(PrepError.InUse, "Still in use", ""));
        await Assert.ThrowsAsync<PrepException>(() => backend.Eject([drive]));
    }

    [Fact]
    public async Task OtherDrivesAreEjectedByTheWindow()
    {
        await backend.Eject([drive]);
        Assert.Empty(helper.Asked);
        Assert.Equal(1, source.Ejected);
    }

    [Fact]
    public async Task ADriveThatWasUnpluggedIsANewLineAndNotSelected()
    {
        using var pc = new FakeBackend(drive);
        var list = new DriveList(pc, Storage.Demo, isDemo: false);
        await list.Look();
        list.Select(list.Drives[0], true);
        pc.Plugged = [drive with { Session = 1 }];
        await list.Look();
        Assert.Single(list.Drives);
        Assert.Empty(list.Targets);
    }
}
