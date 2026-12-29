using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class QuitTests
{
    static async Task<(FakeBackend, DriveList, DriveItem)> SetUp()
    {
        var pc = new FakeBackend(Drive(volumes: Volume()) with { Ids = ["OLD"] }) { Delay = TimeSpan.FromMilliseconds(150) };
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        await list.Look();
        list.SelectAll(true);
        return (pc, list, list.Drives[0]);
    }

    [Fact]
    public void QuittingLetsAFormatFinish() => OneThread.Run(async () =>
    {
        var (pc, list, item) = await SetUp();
        using var _ = pc;
        var format = list.Format([(item, "NEW")]);
        Assert.True(list.IsUnfinished && list.KeepsAwake);
        await list.WindDown();
        Assert.Equal("Ready", item.StatusWords);
        Assert.False(list.KeepsAwake);
        // Every ID on it changed, and it is still the same line.
        Assert.Equal([item.Key], list.Drives.Select(d => d.Key));
        await format;
    });

    [Fact]
    public void QuittingStopsASpeedTest() => OneThread.Run(async () =>
    {
        var (pc, list, item) = await SetUp();
        using var _ = pc;
        var test = list.TestSpeed(5);
        await list.WindDown();
        Assert.Equal(["test"], pc.Calls);
        Assert.False(item.IsBusy || list.KeepsAwake);
        await test;
    });

    [Fact]
    public void QuittingWaitsForARenameAndAnEject() => OneThread.Run(async () =>
    {
        var (pc, list, item) = await SetUp();
        using var _ = pc;
        var rename = list.Rename(item, "B");
        Assert.True(list.IsUnfinished);
        await list.WindDown();
        Assert.Equal("B", item.Name);
        var eject = list.Eject([item]);
        await list.WindDown();
        Assert.Empty(list.Drives);
        await Task.WhenAll(rename, eject);
    });

    [Fact]
    public void AFormatWaitsForARename() => OneThread.Run(async () =>
    {
        var (pc, list, item) = await SetUp();
        using var _ = pc;
        var rename = list.Rename(item, "B");
        await list.Format([(item, "C")]);
        Assert.Equal(["B", "C"], pc.Orders.Select(o => o[0].Options.Name));
        Assert.Equal("C", item.Name);
        await rename;
    });
}
