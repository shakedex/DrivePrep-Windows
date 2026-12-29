using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

/// <summary>Which drives are listed and which are selected.</summary>
public class DriveListTests
{
    static async Task<DriveList> Looked(FakeBackend pc)
    {
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        await list.Look();
        return list;
    }

    [Fact]
    public void AnotherCardInTheReaderIsANewLineAndNotSelected() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive() with { MediaChanges = 1 });
        var list = await Looked(pc);
        list.Select(list.Drives[0], true);
        list.Drives[0].Stage = new Stage.Done("Ready", []);
        pc.Plugged[0] = pc.Plugged[0] with { MediaChanges = 2 };
        await list.Look();
        Assert.Empty(list.Selected);
        Assert.Null(Assert.Single(list.Drives).StatusWords);
    });

    [Fact]
    public void ACardPutIntoAnEmptyReaderAppearsByItself() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend();
        pc.Readers["reader"] = new(null);
        var list = await Looked(pc);
        var looks = pc.Looks;
        await list.LookIfFilesMoved();
        Assert.Equal(looks, pc.Looks);
        pc.Readers["reader"] = new(1);
        pc.Plugged.Add(Drive("reader"));
        await list.LookIfFilesMoved();
        Assert.Single(list.Drives);
        looks = pc.Looks;
        await list.LookIfFilesMoved();
        Assert.Equal(looks, pc.Looks);
    });

    [Fact]
    public void ADriveThatDidNotRespondIsLookedAtAgain() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive() with { State = DriveState.NotResponding, IsFullyRead = false });
        var list = await Looked(pc);
        Assert.Equal("Not responding", list.Drives[0].StatusWords);
        pc.Plugged[0] = Drive(volumes: Volume());
        await list.LookIfFilesMoved();
        Assert.Null(list.Drives[0].StatusWords);
    });

    [Fact]
    public void ReadyEndsWhenTheDriveCanNoLongerBeSeenToBeEmpty() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var list = await Looked(pc);
        list.Drives[0].Stage = new Stage.Done("Ready", []);
        await list.Look();
        Assert.Equal("Ready", list.Drives[0].StatusWords);
        pc.Edit(0, v => v with { UsedBytes = null });
        await list.Look();
        Assert.IsType<Stage.Resting>(list.Drives[0].Stage);
    });

    [Fact]
    public void OneFailedLookDoesNotStopTheNext() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive());
        var list = await Looked(pc);
        var broken = true;
        list.PropertyChanged += (_, _) => { if (broken) throw new InvalidOperationException("boom"); };
        pc.Plugged.Add(Drive("disk10", "B"));
        await Assert.ThrowsAsync<InvalidOperationException>(list.Look);
        broken = false;
        pc.Plugged.Add(Drive("disk11", "C"));
        await list.Look();
        Assert.Equal(3, list.Drives.Count);
    });

    [Fact]
    public void TheAppNeverSelectsADrive() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive());
        var list = await Looked(pc);
        Assert.Empty(list.Selected);
        pc.Plugged.Add(Drive("disk10", "B"));
        await list.Look();
        pc.Plugged.RemoveAt(0);
        await list.Look();
        Assert.Single(list.Drives);
        Assert.Empty(list.Selected);
    });

    [Fact]
    public void ADriveThatComesBackIsNotSelected() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive());
        var list = await Looked(pc);
        var item = list.Drives[0];
        list.Select(item, true);
        Assert.Equal([item], list.Targets);
        pc.Plugged.Clear();
        await list.Look();
        Assert.Empty(list.Selected);
        pc.Plugged.Add(item.Drive);
        await list.Look();
        Assert.NotEqual(item.Key, list.Drives[0].Key);
        Assert.Empty(list.Selected);
    });

    [Fact]
    public void ADriveFormattedElsewhereIsANewLineAndNotSelected() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive() with { Ids = ["OLD"] });
        var list = await Looked(pc);
        var item = list.Drives[0];
        list.Select(item, true);
        pc.Plugged[0] = pc.Plugged[0] with { Ids = ["OTHER"] };
        await list.Look();
        Assert.NotEqual(item.Key, Assert.Single(list.Drives).Key);
        Assert.Empty(list.Selected);
    });

    [Fact]
    public void ADriveBeingErasedKeepsItsLineWhileItIsGone() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk1", "A"), Drive("disk2", "B"));
        var list = await Looked(pc);
        var item = list.Drives[0];
        item.Stage = new Stage.Working(new(PrepStage.Erasing));
        pc.Plugged.RemoveAt(0);
        await list.Look();
        Assert.Equal(["disk1", "disk2"], list.Drives.Select(d => d.Drive.Id));
        item.Stage = Stage.Rest;
        await list.Look();
        Assert.Equal("disk2", Assert.Single(list.Drives).Drive.Id);
    });

    [Fact]
    public void SelectAllLeavesProtectedDrivesOut() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk1", "A"), Drive("disk2", "B"));
        pc.Protected.Protect(pc.Plugged[0]);
        var list = await Looked(pc);
        list.SelectAll(true);
        Assert.Equal(["disk2"], list.Targets.Select(d => d.Drive.Id));
        Assert.Equal("1 of 2 selected", list.Subtitle);
        list.SelectAll(false);
        Assert.Empty(list.Selected);
        Assert.Equal("2 drives", list.Subtitle);
    });

    [Fact]
    public void TheCountSaysWhatIsThere() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend();
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        Assert.False(list.HasLooked);
        await list.Look();
        Assert.True(list.HasLooked);
        Assert.Equal("", list.Subtitle);
        pc.Plugged.Add(Drive());
        await list.Look();
        Assert.Equal("1 drive", list.Subtitle);
        pc.CannotRead = true;
        await list.Look();
        Assert.True(list.CannotRead);
        Assert.Empty(list.Drives);
    });

    [Fact]
    public void ToolsOnlyReachSelectedDrivesThatCanTakeIt() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(
            Drive("ticked", "1", volumes: Volume("A", id: "1")), Drive("other", "2", volumes: Volume("B", id: "2")),
            Drive("unmounted", "3", volumes: Volume("C", used: null, letter: null, id: "3")),
            Drive("offline", "4") with { State = DriveState.Offline }, Drive("stuck", "5") with { State = DriveState.NotResponding });
        var list = await Looked(pc);
        list.SelectOnly(list.Drives.Where(d => d.Drive.Id != "other"));
        static string[] Ids(IEnumerable<DriveItem> items) => [.. items.Select(i => i.Drive.Id)];
        Assert.Equal(["ticked", "unmounted"], Ids(list.Free));
        Assert.Equal(["ticked"], Ids(list.Usable));
        Assert.Equal(["unmounted"], Ids(list.Mountable));
        Assert.Equal(["ticked", "unmounted", "offline"], Ids(list.Ejectable));
        Assert.Equal(["ticked", "unmounted", "offline"], Ids(list.Protectable));
        list.Drives[0].Stage = new Stage.Working(new(PrepStage.Checking));
        Assert.Equal(["unmounted"], Ids(list.Free));
    });

    [Fact]
    public void CopiedFilesShowUpWithoutReplugging() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var list = await Looked(pc);
        Assert.Equal("Empty, 1 TB", list.Drives[0].UsedWords);
        pc.Copy(10_000_000);
        await list.LookIfFilesMoved();
        Assert.Equal(Bytes.Zero, list.Drives[0].Drive.UsedBytes);   // not worth reading everything again
        pc.Copy(500 * GB);
        await list.LookIfFilesMoved();
        Assert.Equal("500 GB of 1 TB", list.Drives[0].UsedWords);
    });

    [Fact]
    public void ChangesMadeOutsideTheAppShowUp() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume() with { IsLocked = true, UsedBytes = null }));
        var list = await Looked(pc);
        Volume Seen() => list.Drives[0].Drive.Volumes[0];

        pc.Edit(0, v => v with { Letter = 'Q' });
        await list.LookIfFilesMoved();
        Assert.Equal('Q', Seen().Letter);

        pc.Edit(0, v => v with { Letter = null });
        await list.LookIfFilesMoved();
        Assert.Null(Seen().Letter);

        pc.Edit(0, v => v with { Name = "FROM_EXPLORER" });
        await list.LookIfFilesMoved();
        Assert.Equal("FROM_EXPLORER", Seen().Name);

        pc.Edit(0, v => v with { IsLocked = false, UsedBytes = new(5 * GB) });
        await list.LookIfFilesMoved();
        Assert.False(Seen().IsLocked);
    });

    [Fact]
    public void ReadyEndsWhenFootageArrivesButNotOnAFreshNtfsDrive() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume(used: 200_000_000, filesystem: "NTFS") with { HoldsNoFiles = true }));
        var list = await Looked(pc);
        list.Drives[0].Stage = new Stage.Done("Ready", []);
        await list.Look();
        Assert.Equal("Ready", list.Drives[0].StatusWords);
        pc.Copy(1);
        await list.Look();
        Assert.Null(list.Drives[0].StatusWords);
    });

    [Fact]
    public void TwinsShowEnoughOfTheirSerial() => OneThread.Run(async () =>
    {
        async Task Shows(string[] serials, string[] words)
        {
            using var pc = new FakeBackend([.. serials.Select((s, n) => Drive("disk" + n, s))]);
            Assert.Equal(words, (await Looked(pc)).Drives.Select(d => d.ModelWords));
        }
        await Shows(["XX1234"], ["Test SSD"]);
        await Shows(["XX1234", "XX1235"], ["Test SSD …1234", "Test SSD …1235"]);
        await Shows(["XA1234", "XB1234"], ["Test SSD …A1234", "Test SSD …B1234"]);
        // Some cheap ones share a serial, or have none. No marker is better than a wrong one.
        await Shows(["1234", "1234"], ["Test SSD", "Test SSD"]);
        await Shows(["", "1234"], ["Test SSD", "Test SSD …1234"]);
    });

    [Fact]
    public void AnOldAnswerNeverLandsOnANewOne() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive());
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        var first = list.Look();
        pc.Plugged.Clear();
        var second = list.Look();
        await Task.WhenAll(first, second);
        Assert.Empty(list.Drives);
    });

    // What is remembered

    [Fact]
    public void ChoicesAreThereAfterARelaunch()
    {
        using var folder = new TemporaryFolder();
        using var pc = new FakeBackend();
        var storage = new Storage(folder.File("a/settings.json"), new TemplateStore(folder.File("a/folders.json")), new ActivityLog(null));
        Assert.Equal(new Recipe(DiskFormat.ExFat, IndexingOff: true, AddsFolders: false), new DriveList(pc, storage, false).Recipe);
        new DriveList(pc, storage, false).Recipe = new(DiskFormat.Ntfs, false, true);
        Assert.Equal(new Recipe(DiskFormat.Ntfs, false, true), new DriveList(pc, storage, false).Recipe);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"format":"Fat16"}""")]
    public void ASettingsFileThatCannotBeReadGivesTheDefaults(string text)
    {
        using var folder = new TemporaryFolder();
        using var pc = new FakeBackend();
        File.WriteAllText(folder.File("settings.json"), text);
        Assert.Equal(new Recipe(), new DriveList(pc, new(folder.File("settings.json"), new(null), new(null)), false).Recipe);
    }

    [Fact]
    public void FoldersAreSaved()
    {
        using var folder = new TemporaryFolder();
        using var pc = new FakeBackend();
        var storage = new Storage(null, new TemplateStore(folder.File("folders.json")), new ActivityLog(null));
        var list = new DriveList(pc, storage, false);
        Assert.Equal(["Footage", "Audio", "Reports"], list.Folders.Select(f => f.Name));
        list.Folders[0].Children.Add(new Folder("A_CAM"));
        list.SaveFolders();
        Assert.Equal(["Footage", @"Footage\A_CAM", "Audio", "Reports"], new DriveList(pc, storage, false).FolderPaths);
        Assert.False(list.FoldersCannotBeSaved);
    }

    [Fact]
    public void SavedFoldersThatCannotBeReadAreKept()
    {
        using var folder = new TemporaryFolder();
        using var pc = new FakeBackend();
        File.WriteAllText(folder.File("folders.json"), "{");
        var list = new DriveList(pc, new(null, new(folder.File("folders.json")), new(null)), false);
        Assert.True(list.FoldersCannotBeSaved);
        list.Folders.Add(new Folder("New"));
        list.SaveFolders();
        Assert.True(list.FoldersCannotBeSaved);
        Assert.Equal("{", File.ReadAllText(folder.File("folders.json")));
    }

    [Fact]
    public void FoldersSurviveSaving()
    {
        const string text = "Footage\n  A_CAM\n    Proxies\n  B_CAM\nAudio";
        Assert.Equal(text, Folder.Text(Folder.Parse(text)));
        var lost = new Folder(" ");
        lost.Children.Add(new Folder("Lost"));
        Assert.Equal("Kept", Folder.Text([lost, new Folder("Kept")]));
    }
}
