using System.Collections.Immutable;
using System.Diagnostics;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit.Tests;

/// <summary>Reading several drives when one of them never answers.</summary>
public sealed class DriveReaderTests : IDisposable
{
    /// <summary>Simulated drives "a", "b"… on disks 1, 2…, each with one volume of the same name.</summary>
    sealed class Raw : IRawDisks
    {
        public List<string> Here = ["a", "b"];
        public string? Stuck;
        public bool ReadsOnly;
        public readonly ManualResetEventSlim Again = new();
        public int Asked, Glances;
        public Dictionary<string, Medium> Readers = [];

        void Touch(string what) { if (Stuck == what) { Interlocked.Increment(ref Asked); Again.Wait(TestContext.Current.CancellationToken); } }
        static DiskNumber Disk(string path) => new((uint)(path[0] - 'a' + 1));
        public List<string> Paths() => [.. Here];
        public ImmutableHashSet<DiskNumber> WindowsDisks() => [new(0)];
        public List<VolumeId> VolumeIds() => [.. Here.Select(h => new VolumeId(h))];
        public List<(DiskNumber Disk, long Offset, Bytes Length)> Extents(VolumeId volume) { if (!ReadsOnly) Touch(volume.Value); return [(Disk(volume.Value), 1, new(900))]; }
        public Drive? Read(string path, ImmutableHashSet<DiskNumber> windows, ILookup<DiskNumber, (VolumeId Id, long Offset, Bytes Length)> volumes)
        {
            Touch(path);
            return new Drive(path, "T7", new(1000), "USB", new Link(Serial: path), [.. volumes[Disk(path)].Select(v => new Volume(v.Id, "PROD", 'E', "exFAT", new(900), new(5), true))]) { Ids = ["gpt:" + path] };
        }
        public RawDevice WithoutMedium(string path) => new() { Path = path, Number = Disk(path), Bus = STORAGE_BUS_TYPE.BusTypeUsb, Product = "T7", IsStuck = true };
        public VolumeGlance Glance(VolumeId volume) { Interlocked.Increment(ref Glances); Touch(volume.Value); return new(new(5), 'E', "PROD"); }
        public Medium? Medium(string path) { Touch(path); return Readers.GetValueOrDefault(path); }
    }

    readonly Raw raw = new();
    readonly DriveReader reader;
    public DriveReaderTests() => reader = new(raw, TimeSpan.FromMilliseconds(300));
    public void Dispose() => raw.Again.Set();

    /// <summary>Fails instead of waiting for a drive that never answers.</summary>
    static Task<T> InTime<T>(Task<T> work) => work.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    async Task<IReadOnlyList<Drive>> Drives() => await InTime(reader.Drives()) ?? throw new InvalidOperationException("Can't read the drives");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // Windows can't even say which disk its volume is on
    public async Task AStuckDriveKeepsItsLineAndTheOthersAreRead(bool readsOnly)
    {
        await Drives();
        (raw.Stuck, raw.ReadsOnly) = ("a", readsOnly);
        var drives = await Drives();
        Assert.Equal(["a", "b"], drives.Select(d => d.Id));
        Assert.Equal((DriveState.NotResponding, false), (drives[0].State, drives[0].IsFullyRead));
        Assert.Equal(["gpt:a"], drives[0].Ids);   // so a protected one still counts as protected
        Assert.Equal(("PROD", null), (drives[0].Volumes[0].Name, drives[0].Volumes[0].UsedBytes));
        Assert.Equal(DriveState.Ok, drives[1].State);
        Assert.Equal(new Bytes(5), drives[1].Volumes[0].UsedBytes);
    }

    [Fact]
    public async Task ADriveThatWasStuckFromTheStartIsShownToo()
    {
        raw.Stuck = "a";
        var drive = (await Drives())[0];
        Assert.Equal(("a", DriveState.NotResponding, "T7"), (drive.Id, drive.State, drive.Model));
        Assert.False(drive.IsEmpty || drive.HoldsNoVolumes);
    }

    [Fact]
    public async Task AStuckDriveIsAskedOnceAndHoldsUpOnlyTheFirstLook()
    {
        (raw.Stuck, raw.ReadsOnly) = ("a", true);
        await Drives();
        var watch = Stopwatch.StartNew();
        await Drives();
        await Drives();
        Assert.True(watch.ElapsedMilliseconds < 250, $"{watch.ElapsedMilliseconds} ms");
        Assert.Equal(1, raw.Asked);
    }

    [Fact]
    public async Task WhenItAnswersAgainItIsReadAgain()
    {
        (raw.Stuck, raw.ReadsOnly) = ("a", true);
        await Drives();
        raw.Stuck = null;
        raw.Again.Set();
        for (var n = 0; n < 50 && (await Drives())[0].State != DriveState.Ok; n++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(DriveState.Ok, (await Drives())[0].State);
    }

    [Fact]
    public async Task AGlanceLeavesOutAStuckVolumeAndTakesAVolumeOnTwoDisksOnce()
    {
        raw.Stuck = "a";
        Volume V(string id) => new(new(id), "PROD", 'E', "exFAT", new(900), new(5), true);
        var watch = Stopwatch.StartNew();
        var seen = await InTime(reader.Glance([V("a"), V("b"), V("b")]));
        Assert.Equal(["b"], seen.Keys.Select(k => k.Value));
        Assert.True(watch.ElapsedMilliseconds < 3000);
    }

    [Fact]
    public async Task OnlyReadersAndSticksHaveAMediumToWatch()
    {
        raw.Here = ["a", "b", "c"];
        raw.Readers = new() { ["b"] = new(3u), ["c"] = new(null) };
        raw.Stuck = "a";
        var media = await InTime(reader.Media());
        Assert.Equal([("b", 3u), ("c", null)], media.OrderBy(m => m.Key).Select(m => (m.Key, m.Value.Changes)));
    }
}
