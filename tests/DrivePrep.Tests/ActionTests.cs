using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

/// <summary>Formatting, renaming and the other jobs, as far as the window goes.</summary>
public class ActionTests
{
    static async Task<DriveList> Looked(FakeBackend pc, bool isDemo = true)
    {
        var list = new DriveList(pc, Storage.Demo, isDemo);
        await list.Look();
        return list;
    }

    static Drive Mounted(string id, string? serial = null, string filesystem = "exFAT") =>
        Drive(id, serial ?? id, volumes: Volume("A", id: "volume-" + id, filesystem: filesystem));

    // Format

    [Fact]
    public void ABadNameIsNeverErased() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        var list = await Looked(pc);
        foreach (var name in new[] { "", "  ", "TWELVE_CHARS", "A/B" }) await list.Format([(list.Drives[0], name)]);
        Assert.Empty(pc.Calls);
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.Equal("Ready", list.Drives[0].StatusWords);
    });

    [Fact]
    public void ADriveThatLeftIsNotErased() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        var list = await Looked(pc);
        var item = list.Drives[0];
        pc.Plugged.Clear();
        await list.Look();
        await list.Format([(item, "NEW")]);
        Assert.Empty(pc.Calls);
        Assert.False(item.IsWorking);
    });

    [Fact]
    public void FiveDrivesAreOneOrder() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend([.. Enumerable.Range(1, 5).Select(n => Mounted("disk" + n))]);
        var list = await Looked(pc);
        await list.Format([.. list.Drives.Select((d, n) => (d, " PROD_0" + (n + 1) + " "))]);
        Assert.Equal(["PROD_01", "PROD_02", "PROD_03", "PROD_04", "PROD_05"], Assert.Single(pc.Orders).Select(o => o.Options.Name));
        Assert.All(list.Drives, d => Assert.Equal("Ready", d.StatusWords));
        Assert.Equal(["PROD_01", "PROD_02", "PROD_03", "PROD_04", "PROD_05"], list.Drives.Select(d => d.Name));
    });

    [Fact]
    public void OneBadDriveDoesNotStopTheOthers() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"), Mounted("disk2"), Mounted("disk3"));
        pc.Protected.Protect(pc.Plugged[0]);
        var list = await Looked(pc);
        await list.Format([(list.Drives[0], "X"), (list.Drives[1], "TWELVE_CHARS"), (list.Drives[2], "GOOD")]);
        Assert.Equal(["disk3"], Assert.Single(pc.Orders).Select(o => o.Drive.Id));
        Assert.Equal("Protected", list.Drives[0].StatusWords);
    });

    [Fact]
    public void AFormattedDriveIsNoLongerSelected() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"), Mounted("disk2"));
        var list = await Looked(pc);
        list.SelectAll(true);
        await list.Format([(list.Drives[0], "NEW")]);   // or the next format would take it along
        Assert.Equal([list.Drives[1]], list.Targets);
    });

    [Fact]
    public void DecliningThePromptChangesNothing() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Declined()));
        var list = await Looked(pc, isDemo: false);
        var said = 0;
        list.Announced += (_, _) => said++;
        var item = list.Drives[0];
        list.Select(item, true);
        var (stage, speed) = (new Stage.Done("Folders added", []), new SpeedResult(1, 2, [], Bytes.Zero));
        (item.Stage, item.Speed) = (stage, speed);
        await list.Format([(item, "NEW")]);
        Assert.Equal((stage, speed, "A", null), (item.Stage, item.Speed, item.Name, item.Trouble));
        Assert.Equal([item], list.Targets);
        Assert.Equal(0, said);
    });

    [Fact]
    public void AnErrorFromBeforeComesBackWhenThePromptIsDeclined() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Declined()));
        var list = await Looked(pc);
        list.Drives[0].Trouble = new("Not finished");
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.Equal("Not finished", list.Drives[0].StatusWords);   // it still isn't
    });

    [Theory]
    [InlineData(PrepError.Failed, "Couldn’t erase")]
    [InlineData(PrepError.NotFinished, "Not finished")]
    public void AProblemAfterTheEraseIsNotCalledAFailedErase(PrepError error, string title) => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Failed(new(error, "busy"))));
        var list = await Looked(pc);
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.Equal(new Trouble(title, "busy"), list.Drives[0].Trouble);
        Assert.Equal("A", list.Drives[0].Name);
        Assert.Single(list.Drives);
        Assert.False(list.KeepsAwake);
    });

    [Theory]
    [InlineData(PrepStage.Checking, false, "Couldn’t erase")]
    [InlineData(PrepStage.Checking, true, "Couldn’t erase")]
    [InlineData(PrepStage.Erasing, false, "Not finished")]
    [InlineData(PrepStage.Erasing, true, "Not finished")]
    [InlineData(PrepStage.Verifying, false, "Not finished")]
    public void AJobThatEndsWithoutAnAnswerIsNeverReady(PrepStage last, bool throws, string title) => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) =>
        {
            for (var stage = PrepStage.Checking; stage <= last; stage++) await events.WriteAsync(new(order.Drive.Id, new(stage)));
            if (throws) throw new IOException("The pipe is broken");
        };
        var list = await Looked(pc);
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.Equal(title, list.Drives[0].StatusWords);
        Assert.False(list.IsUnfinished);
    });

    [Fact]
    public void IndexingOffIsNotOrderedForExFat() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"), Mounted("disk2", filesystem: "NTFS"));
        var list = await Looked(pc);
        list.SelectAll(true);
        await list.IndexingOff();
        Assert.Equal(["disk2"], Assert.Single(pc.Orders).Select(o => o.Drive.Id));
        Assert.Equal(("Indexing off", null), (list.Drives[1].StatusWords, list.Drives[0].StatusWords));
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.False(pc.Orders[1][0].Options.IndexingOff);
        list.Recipe = list.Recipe with { Format = DiskFormat.Ntfs };
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.True(pc.Orders[2][0].Options.IndexingOff);
    });

    [Fact]
    public void FoldersAreOrderedOnlyWhenTheyWereAskedFor() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"));
        var list = await Looked(pc);
        await list.Format([(list.Drives[0], "NEW")]);
        list.Recipe = list.Recipe with { AddsFolders = true };
        await list.Format([(list.Drives[0], "NEW")]);
        list.SelectAll(true);
        await list.AddFolders();
        Assert.Equal([0, 3, 3], pc.Orders.Select(o => o[0].Options.Folders.Length));
        Assert.Null(pc.Orders[2][0].Options.Format);
        Assert.Equal("Folders added", list.Drives[0].StatusWords);
    });

    [Fact]
    public void FoldersWindowsCannotMakeStopTheOrder() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"));
        var list = await Looked(pc);
        list.SelectAll(true);
        list.Folders.Add(new Folder("CON"));
        await list.AddFolders();
        list.Recipe = list.Recipe with { AddsFolders = true };
        await list.Format([(list.Drives[0], "NEW")]);
        Assert.Empty(pc.Calls);
    });

    // Rename

    [Fact]
    public void ANameTheDriveCannotTakeIsRefused() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        var list = await Looked(pc);
        await list.Rename(list.Drives[0], "MUCH_TOO_LONG");
        Assert.Equal(("A", "11 characters max"), (list.Drives[0].Name, list.Drives[0].Trouble?.Title));
        Assert.Empty(pc.Calls);
        await list.Rename(list.Drives[0], " A ");   // no change
        Assert.Empty(pc.Calls);
        await list.Rename(list.Drives[0], " B ");
        Assert.Equal(("B", null), (list.Drives[0].Name, list.Drives[0].StatusWords));
    });

    [Fact]
    public void ADeclinedRenameKeepsTheOldName() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Declined()));
        var list = await Looked(pc);
        await list.Rename(list.Drives[0], "B");
        Assert.Equal(("A", null), (list.Drives[0].Name, list.Drives[0].StatusWords));
        Assert.False(list.IsUnfinished);
    });

    [Fact]
    public void AFailedRenameSaysSo() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"));
        pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Failed(new(PrepError.DriveChanged))));
        var list = await Looked(pc);
        await list.Rename(list.Drives[0], "B");
        Assert.Equal(new Trouble("Couldn’t rename", "Not the drive you selected"), list.Drives[0].Trouble);
    });

    // Speed

    [Fact]
    public void SpeedTestsRunOneAtATime() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"), Mounted("disk2")) { Delay = TimeSpan.FromMilliseconds(80) };
        var list = await Looked(pc);
        list.SelectAll(true);
        var tests = list.TestSpeed(5);
        await Task.Delay(30);
        Assert.Equal(["Writing", "Waiting"], list.Drives.Select(d => d.StatusWords));
        await tests;
        Assert.Equal(["test", "test ended", "test", "test ended"], pc.Calls);
        Assert.All(list.Drives, d => Assert.NotNull(d.Speed));
        Assert.False(list.IsUnfinished);
    });

    [Fact]
    public void AStoppedSpeedTestLeavesTheDriveAsItWas() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1"), Mounted("disk2")) { TestNeverEnds = true };
        var list = await Looked(pc);
        list.SelectAll(true);
        var ready = list.Drives[0].Stage = new Stage.Done("Ready", []);
        var tests = list.TestSpeed(5);
        await pc.TestBegan;
        list.Stop(list.Drives[1]);   // the one that waits
        list.Stop(list.Drives[0]);
        await tests;
        Assert.Equal(["test"], pc.Calls);
        Assert.Equal((ready, null, null), (list.Drives[0].Stage, list.Drives[0].Trouble, list.Drives[0].Speed));
    });

    [Fact]
    public void AFailedSpeedTestSaysSo() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1")) { TestFails = new PrepException(PrepError.NotEnoughSpace) };
        var list = await Looked(pc);
        list.SelectAll(true);
        await list.TestSpeed(5);
        Assert.Equal(new Trouble("Speed test failed", "Not enough free space"), list.Drives[0].Trouble);
    });

    [Fact]
    public void ALeftoverTestFileStaysUntilItsButtonIsPressed() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume() with { LeftoverBytes = new(5) }));
        var list = await Looked(pc);
        await list.Look();
        Assert.Equal(new Bytes(5), list.Drives[0].LeftoverBytes);
        Assert.Empty(pc.Calls);
        await list.RemoveLeftover(list.Drives[0]);
        Assert.Equal((null, null), (list.Drives[0].LeftoverBytes, list.Drives[0].Trouble));
    });

    // Notifications

    [Fact]
    public void TheEndOfAJobIsAnnouncedButNotInTheDemo() => OneThread.Run(async () =>
    {
        foreach (var demo in new[] { false, true })
        {
            using var pc = new FakeBackend(Mounted("disk1"));
            var list = await Looked(pc, demo);
            var said = new List<(string, bool)>();
            list.Announced += (words, good) => said.Add((words, good));
            await list.Format([(list.Drives[0], "NEW")]);
            pc.Prepares = async (order, events) => await events.WriteAsync(new(order.Drive.Id, End: new Outcome.Failed(new(PrepError.InUse))));
            list.SelectAll(true);
            await list.AddFolders();
            await list.TestSpeed(5);
            Assert.Equal(demo ? [] : [("NEW is ready", true), ("NEW: Didn’t work", false), ("NEW writes at 1 MB/s", true)], said);
        }
    });

    [Fact]
    public void CopyDetailsTakesTheSelectedDrivesWithErrors() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk1")) { EjectFails = new PrepException(PrepError.InUse) };
        var list = await Looked(pc);
        list.SelectAll(true);
        Assert.Null(list.Reports);
        await list.Eject(list.Ejectable);
        Assert.Contains("Still in use", list.Reports);
        Assert.StartsWith("DrivePrep 0.0.0, Windows 10.0.", list.Reports);
        list.SelectAll(false);
        Assert.Null(list.Reports);
    });

    [Fact]
    public void AProtectedDriveIsLeftAloneAlsoAfterARelaunch() => OneThread.Run(async () =>
    {
        foreach (var letter in new char?[] { 'E', null })
        {
            using var pc = new FakeBackend(Drive(volumes: Volume(letter: letter, filesystem: "NTFS") with { LeftoverBytes = new(5) }));
            pc.Protected.Protect(pc.Plugged[0]);
            for (var launch = 0; launch < 2; launch++)
            {
                var list = await Looked(pc);
                Assert.True(list.Drives[0].IsProtected);
                await TryEverything(list);
            }
            Assert.Empty(pc.Calls);
        }
    });

    [Fact]
    public void ABrokenListLeavesEveryDriveAlone() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Mounted("disk9"), Mounted("disk10"));
        File.WriteAllText(pc.Protected.File, "{");
        await TryEverything(await Looked(pc));
        Assert.Empty(pc.Calls);
    });

    /// <summary>Everything the window can ask for, on every drive.</summary>
    static async Task TryEverything(DriveList list)
    {
        list.SelectOnly(list.Drives);
        await list.IndexingOff();
        await list.AddFolders();
        await list.TestSpeed(5);
        await list.Format([.. list.Drives.Select(d => (d, "NEW"))]);
        await list.Mount([.. list.Drives]);
        await list.Eject([.. list.Drives]);
        foreach (var item in list.Drives.ToList())
        {
            await list.Rename(item, "NEW");
            await list.RemoveLeftover(item);
        }
    }
}
