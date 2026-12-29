using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class ProtectTests
{
    static async Task<DriveList> Looked(FakeBackend pc)
    {
        var list = new DriveList(pc, Storage.Demo, isDemo: true);
        await list.Look();
        return list;
    }

    [Fact]
    public void OnlyTheSelectedDriveIsProtected() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk9", "A"), Drive("disk10", "B"));
        var list = await Looked(pc);
        list.Select(list.Drives[0], true);
        list.Protect();
        Assert.Equal([true, false], list.Drives.Select(d => d.IsProtected));
        Assert.Empty(list.Selected);
        list.SelectOnly(list.Drives);
        Assert.Equal([list.Drives[1]], list.Free);
        list.Unprotect(list.Drives[0]);
        Assert.False(list.Drives[0].IsProtected);
    });

    [Fact]
    public void ABrokenListLocksEveryDrive() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk9", "A"), Drive("disk10", "B"));
        File.WriteAllText(pc.Protected.File, "{");
        var list = await Looked(pc);
        Assert.True(list.ProtectedUnreadable);
        list.SelectOnly(list.Drives);
        Assert.Empty(list.Free);
        list.Unprotect(list.Drives[0]);
        Assert.All(list.Drives, d => Assert.True(d.IsProtected));
        Assert.Equal("Still protected", list.Drives[0].StatusWords);
        Assert.Equal("{", File.ReadAllText(pc.Protected.File));
    });

    [Fact]
    public void ADriveThatCannotBeRecognisedIsNotProtectedInSecret() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(serial: null));
        var list = await Looked(pc);
        list.SelectOnly(list.Drives);
        list.Protect();
        Assert.False(list.Drives[0].IsProtected);
        Assert.Equal(("Couldn’t protect", "Format it first"), (list.Drives[0].Trouble?.Title, list.Drives[0].Trouble?.Detail));
        Assert.Single(list.Selected);
    });

    [Fact]
    public void UnprotectNeedsExactlyOneProtectedDrive() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("disk9", "A"), Drive("disk10", "B"));
        pc.Protected.Protect(pc.Plugged[1]);
        var list = await Looked(pc);
        Assert.Null(list.Unlockable);
        list.SelectOnly([list.Drives[0]]);
        Assert.Null(list.Unlockable);
        list.SelectOnly(list.Drives);
        Assert.Null(list.Unlockable);
        list.SelectOnly([list.Drives[1]]);
        Assert.Same(list.Drives[1], list.Unlockable);
        File.WriteAllText(pc.Protected.File, "{");
        await list.Look();
        Assert.Null(list.Unlockable);
    });
}
