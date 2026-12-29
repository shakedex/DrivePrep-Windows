using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class MountEjectTests
{
    static async Task<DriveList> Looked(FakeBackend pc)
    {
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        await list.Look();
        return list;
    }

    static Volume Unmounted(string name = "A") => Volume(name, used: null, letter: null);

    [Fact]
    public void MountTakesOnlyWhatIsNotMounted() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk1", "1", volumes: Volume("A")), Drive("disk2", "2", volumes: Unmounted("B")));
        var list = await Looked(pc);
        list.SelectAll(true);
        Assert.Equal("Not mounted", list.Drives[1].StatusWords);
        var mounting = list.Mount(list.Mountable);
        Assert.Equal([null, "Mounting"], list.Drives.Select(d => d.StatusWords));
        await mounting;
        Assert.Equal('M', list.Drives[1].Volume?.Letter);
        Assert.False(list.Drives[1].CanMount);
        Assert.False(list.IsUnfinished);
    });

    [Fact]
    public void ABlankDriveHasNothingToMount() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive());
        var list = await Looked(pc);
        await list.Mount(list.Drives);
        Assert.Empty(pc.Calls);
    });

    [Fact]
    public void EveryVolumeKeepsItsLineBeforeAndAfterMounting() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: [Volume("A"), Unmounted("BACKUP"), Unmounted("SPARE")]));
        var list = await Looked(pc);
        var item = list.Drives[0];
        var mounting = list.Mount([item], new("volume-BACKUP"));
        Assert.Equal(new VolumeId("volume-BACKUP"), item.MountingVolume);
        await mounting;
        Assert.Null(item.MountingVolume);
        Assert.Equal([("A", true), ("BACKUP", true), ("SPARE", false)], item.VolumeLines.Select(v => (v.Name, v.IsMounted)));
    });

    [Fact]
    public void AFailedMountSaysSo() => OneThread.Run(async () =>
    {
        foreach (var error in new Exception[] { new PrepException(PrepError.NoFreeLetter), new IOException("No free drive letter") })
        {
            using var pc = new FakeBackend(Drive(volumes: Unmounted())) { MountFails = error };
            var list = await Looked(pc);
            await list.Mount(list.Drives);
            Assert.Equal(("Couldn’t mount", "No free drive letter"), (list.Drives[0].Trouble?.Title, list.Drives[0].Trouble?.Detail));
            Assert.True(list.Drives[0].CanMount);
        }
    });

    [Fact]
    public void AnEjectedDriveLeavesTheList() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk1", "1", volumes: Volume()), Drive("disk2", "2") with { State = DriveState.Offline });
        var list = await Looked(pc);
        list.SelectAll(true);
        var ejecting = list.Eject(list.Ejectable);
        Assert.All(list.Drives, d => Assert.Equal("Ejecting", d.StatusWords));
        await ejecting;
        Assert.Equal(["eject disk1", "eject disk2"], pc.Calls);
        Assert.Empty(list.Drives);
        Assert.False(list.IsUnfinished);
    });

    [Fact]
    public void AFailedEjectStaysAndSaysSo() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive()) { EjectFails = new PrepException(PrepError.InUse) };
        var list = await Looked(pc);
        list.SelectAll(true);
        await list.Eject(list.Ejectable);
        Assert.Equal(new Trouble("Couldn’t eject", "Still in use"), Assert.Single(list.Drives).Trouble);
        Assert.Single(list.Selected);
    });

    [Theory]
    [InlineData("protected")]
    [InlineData("busy")]
    [InlineData("not selected")]
    public void ATwoBayEnclosureIsNotEjectedWhenTheOtherDriveMustStay(string why) => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(
            Drive("bay1", "S", volumes: Volume("A")) with { DeviceGroup = "box", Ids = ["1"] },
            Drive("bay2", "S", size: 2 * TB, volumes: Volume("MY_FILES")) with { DeviceGroup = "box", Ids = ["2"] });
        if (why == "protected") pc.Protected.Protect(pc.Plugged[1]);
        var list = await Looked(pc);
        list.SelectOnly(why == "not selected" ? [list.Drives[0]] : list.Drives);
        if (why == "busy") list.Drives[1].Stage = new Stage.Working(new(PrepStage.Erasing));
        await list.Eject(list.Ejectable);
        Assert.Empty(pc.Calls);
        Assert.Equal(new Trouble("Couldn’t eject", "Shared with MY_FILES"), list.Drives[0].Trouble);
        Assert.Null(list.Drives[1].Trouble);
    });

    [Fact]
    public void ATwoBayEnclosureIsEjectedOnce() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("bay1", "1") with { DeviceGroup = "box" }, Drive("bay2", "2") with { DeviceGroup = "box" });
        var list = await Looked(pc);
        list.SelectAll(true);
        await list.Eject(list.Ejectable);
        Assert.Equal(["eject bay1+bay2"], pc.Calls);
        Assert.Empty(list.Drives);
    });
}
