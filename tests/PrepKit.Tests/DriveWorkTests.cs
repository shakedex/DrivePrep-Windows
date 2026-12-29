using System.Collections.Immutable;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit.Tests;

/// <summary>What the window does without permission. The volume is a temporary folder.</summary>
public sealed class DriveWorkTests : IDisposable
{
    sealed class FakeSource : IDriveSource
    {
        public Drive? Now;
        public bool Stayed = true, Card;
        public string[] Together = ["d"];
        public List<string> Ejected { get; } = [];
        public event Action? Changed { add { } remove { } }
        public Task<IReadOnlyList<Drive>?> Drives() => Task.FromResult<IReadOnlyList<Drive>?>(Now is null ? [] : [Now]);
        public Drive? Read(string id) => Now is { } drive ? drive with { Id = id } : null;
        public Task<IReadOnlyDictionary<VolumeId, VolumeGlance>> Glance(IEnumerable<Volume> volumes) => Task.FromResult<IReadOnlyDictionary<VolumeId, VolumeGlance>>(new Dictionary<VolumeId, VolumeGlance>());
        public Task<IReadOnlyDictionary<string, Medium>> Media() => Task.FromResult<IReadOnlyDictionary<string, Medium>>(new Dictionary<string, Medium>());
        public bool StayedConnected(Drive drive) => Stayed;
        public IReadOnlyList<string> OnSameDevice(Drive drive) => Together;
        public bool IsCard(Drive drive) => Card;
        public void Eject(Drive drive) => Ejected.Add(drive.Id);
    }

    readonly TemporaryFolder folder = new(), volume = new();
    readonly ProtectedDrives list;
    readonly Drive drive;
    readonly FakeSource source = new();
    readonly DriveWork work;
    string Root => volume.File("");

    public DriveWorkTests()
    {
        list = new ProtectedDrives(folder.File("protected.json"));
        drive = new Drive("d", "T7", new(1000), "USB", new Link(Serial: "S1"), [new(new(Root.TrimEnd('\\')), "A", 'E', "exFAT", new(900), new(5), true)]) { Ids = ["gpt:1"] };
        source.Now = drive;
        work = new DriveWork(source, list);
    }
    public void Dispose() { folder.Dispose(); volume.Dispose(); }

    PrepResult Folders(params string[] names) => work.AddFolders(drive, [.. names], _ => { });
    void AssertRefused(PrepError expected)
    {
        File.WriteAllText(Path.Combine(Root, SpeedTest.FileName), "left");
        foreach (var action in new Action[]
        {
            () => Folders("Footage"), () => work.TestSpeed(drive, new(16 << 20), _ => { }, TestContext.Current.CancellationToken),
            () => work.RemoveLeftover(drive with { Volumes = [drive.Volumes[0] with { LeftoverBytes = new(4) }] }), () => work.Eject([drive]),
        })
            Assert.Equal(expected, Assert.Throws<PrepException>(action).Error);
        Assert.Equal([SpeedTest.FileName], Directory.EnumerateFileSystemEntries(Root).Select(Path.GetFileName));
        Assert.Empty(source.Ejected);
    }

    [Fact]
    public void FoldersAreMadeAndExistingFilesStay()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Footage"));
        File.WriteAllText(Path.Combine(Root, "Footage", "a.mov"), "footage");
        Assert.Empty(Folders("Footage", @"Footage\A", "Audio").Warnings);
        Assert.True(Directory.Exists(Path.Combine(Root, "Footage", "A")));
        Assert.Equal("footage", File.ReadAllText(Path.Combine(Root, "Footage", "a.mov")));
    }

    [Fact] public void AProtectedDriveIsNotTouched() { list.Protect(drive); AssertRefused(PrepError.Protected); }
    [Fact] public void AnUnreadableListProtectsEveryDrive() { File.WriteAllText(list.File, "{"); AssertRefused(PrepError.ListUnreadable); }
    [Fact] public void ADriveThatWasUnpluggedIsNotTouched() { source.Stayed = false; AssertRefused(PrepError.DriveChanged); }
    [Fact] public void AnotherDriveInItsPlaceIsNotTouched() { source.Now = drive with { Ids = ["gpt:2"] }; AssertRefused(PrepError.DriveChanged); }
    [Fact] public void ADriveThatIsGoneIsNotTouched() { source.Now = null; AssertRefused(PrepError.DriveChanged); }

    [Fact]
    public void NothingIsWrittenToAVolumeThePersonDidNotSee()
    {
        source.Now = drive with { Volumes = [drive.Volumes[0], new(new(folder.File("other")), "B", 'F', "exFAT", new(950), new(0), true)] };
        Assert.Equal(PrepError.DriveChanged, Assert.Throws<PrepException>(() => Folders("Footage")).Error);
    }

    [Fact]
    public void OnlyALeftoverThatWasShownIsRemoved()
    {
        var file = Path.Combine(Root, SpeedTest.FileName);
        File.WriteAllText(file, "left");
        work.RemoveLeftover(drive);
        Assert.True(File.Exists(file));
        work.RemoveLeftover(drive with { Volumes = [drive.Volumes[0] with { LeftoverBytes = new(4) }] });
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void AnOfflineDriveCanStillBeEjected()
    {
        source.Now = drive with { State = DriveState.Offline };
        work.Eject([drive]);
        Assert.Equal(["d"], source.Ejected);
    }

    [Fact]
    public void ADeviceWithADriveNobodySelectedIsNotEjected()
    {
        source.Together = ["d", "other bay"];
        Assert.Throws<PrepException>(() => work.Eject([drive]));
        Assert.Empty(source.Ejected);
        source.Together = ["D"];
        work.Eject([drive]);
        Assert.Single(source.Ejected);
    }

    [Fact]
    public void BothBaysAreCheckedAndEjectedOnce()
    {
        var twin = drive with { Id = "e" };
        source.Together = ["d", "e"];
        work.Eject([drive, twin]);
        Assert.Single(source.Ejected);
    }

    [Fact]
    public void ACardIsLeftToTheHelper()
    {
        source.Card = true;
        source.Together = ["d", "another slot"];
        Assert.True(work.CheckEject([drive]));
    }

    [Theory]
    [InlineData("Generic", "STORAGE DEVICE", true, 1, true)]
    [InlineData("Lexar", "Multi-Card Reader", true, 1, true)]
    [InlineData("", "Slot", true, 2, true)]
    [InlineData("SanDisk", "Ultra", true, 1, false)]
    [InlineData("Samsung", "Flash Drive", true, 1, false)]
    [InlineData("Dual Bay", "Reader", false, 2, false)]
    public void ACardIsToldFromAStick(string vendor, string product, bool removable, int disks, bool expected) =>
        Assert.Equal(expected, Ejector.IsCard(new RawDevice { Path = "p", Vendor = vendor, Product = product, HasRemovableMedia = removable, Bus = STORAGE_BUS_TYPE.BusTypeUsb }, disks));

    [Fact]
    public void WhatHoldsTheDriveIsNamed()
    {
        Assert.Equal("Still in use by resolve.exe", Ejector.Refusal(PNP_VETO_TYPE.PNP_VetoWindowsApp, @"C:\Apps\resolve.exe").Message);
        Assert.Equal("Still in use", Ejector.Refusal(PNP_VETO_TYPE.PNP_VetoOutstandingOpen, @"STORAGE\Volume").Message);
    }

    [Fact]
    public void ItsOwnLetterComesFirstAndNetworkDrivesNever()
    {
        const uint taken = 0b11100;   // C, D and E
        Assert.StartsWith("EFHI", DriveLetters.For(drive, taken, ['g', 'Z']));
        Assert.DoesNotContain(DriveLetters.For(drive, taken, ['g', 'Z']), l => l is 'A' or 'B' or 'C' or 'D' or 'G' or 'Z');
        var blank = drive with { Volumes = [] };
        Assert.StartsWith("FG", DriveLetters.For(blank, taken, []));
    }

    [Fact]
    public void AReplugIsCountedEvenWhenTheDriveIsBack()
    {
        using var watcher = new DriveWatcher();
        Assert.Equal(0, watcher.Session(@"\\?\made-up"));
        watcher.Count(@"\\?\made-up");
        watcher.Count(@"\\?\MADE-UP");
        Assert.Equal(2, watcher.Session(@"\\?\made-up"));
    }
}
