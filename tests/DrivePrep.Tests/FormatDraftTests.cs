using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class FormatDraftTests
{
    static async Task<(DriveList, FormatDraft)> Open(FakeBackend pc)
    {
        var list = new DriveList(pc, Storage.Demo, isDemo: false);
        await list.Look();
        list.SelectAll(true);
        return (list, new FormatDraft(list));
    }

    [Fact]
    public void EraseWaitsForAFreshReading() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var (_, draft) = await Open(pc);
        Assert.False(draft.CanErase);
        await draft.Erase();
        Assert.Empty(pc.Orders);
        await draft.Refresh();
        Assert.True(draft.CanErase);
        await draft.Erase();
        Assert.Single(pc.Orders);
    });

    [Fact]
    public void EraseWaitsForGoodNames() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var (_, draft) = await Open(pc);
        await draft.Refresh();
        draft.Rows[0].NewName = "TWELVE_CHARS";
        Assert.Equal((false, "11 characters max"), (draft.CanErase, draft.Rows[0].Problem));
        draft.Format = DiskFormat.Ntfs;
        Assert.Equal((true, null), (draft.CanErase, draft.Rows[0].Problem));
        draft.Rows[0].NewName = "  ";
        Assert.False(draft.CanErase);
    });

    [Fact]
    public void TheButtonNamesTheWholeDrive() => OneThread.Run(async () =>
    {
        using var one = new FakeBackend(Drive(volumes: Volume("PROD_01")));
        var (_, single) = await Open(one);
        Assert.Equal(("Format", "Erase PROD_01", false), (single.Title, single.EraseLabel, single.CanNumber));
        using var two = new FakeBackend(Drive(volumes: [Volume("SHUTTLE"), Volume("BACKUP", letter: 'F', size: 5)]));
        Assert.Equal("Erase Test SSD", (await Open(two)).Item2.EraseLabel);
        using var three = new FakeBackend(Drive("a", "1", volumes: Volume()), Drive("b", "2", volumes: Volume()), Drive("c", "3", volumes: Volume()));
        var (_, many) = await Open(three);
        Assert.Equal(("Format 3 Drives", "Erase 3 Drives", true), (many.Title, many.EraseLabel, many.CanNumber));
    });

    [Fact]
    public void WhatWillBeLostIsMarked() => OneThread.Run(async () =>
    {
        async Task Says(string words, bool isLoss, Drive drive)
        {
            using var pc = new FakeBackend(drive);
            var row = (await Open(pc)).Item2.Rows[0];
            Assert.Equal((words, isLoss), (row.Contents, row.IsLoss));
        }
        await Says("812 GB", true, Drive(volumes: Volume(used: 812 * GB)));
        await Says("812 GB + unread", true, Drive(volumes: [Volume(used: 812 * GB), Volume("B", null, null)]));
        await Says("Unread", true, Drive(volumes: Volume(used: null, letter: null, filesystem: "APFS")));
        await Says("Unread", true, Drive() with { HasPartitionTable = false });
        await Says("Empty", false, Drive(volumes: Volume()));
        await Says("No volumes", false, Drive());
    });

    [Fact]
    public void AnUnpluggedDriveLeavesTheDialogForGood() => OneThread.Run(async () =>
    {
        var (a, b) = (Drive("a", "1", volumes: Volume("A")), Drive("b", "2", volumes: Volume("B")));
        using var pc = new FakeBackend(a, b);
        var (list, draft) = await Open(pc);
        await draft.Refresh();
        pc.Plugged = [b];
        await list.Look();
        Assert.Equal(["B"], draft.Rows.Select(r => r.OldNames));
        pc.Plugged = [a, b];
        await list.Look();
        Assert.Equal(["B"], draft.Rows.Select(r => r.OldNames));
        Assert.False(draft.ShouldClose);
        pc.Plugged = [];
        await list.Look();
        Assert.Equal((true, false), (draft.ShouldClose, draft.CanErase));
    });

    [Fact]
    public void NumberingContinuesFromTheFirst() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive("a", "1", volumes: Volume()), Drive("b", "2", volumes: Volume()), Drive("c", "3", volumes: Volume()));
        var (_, draft) = await Open(pc);
        draft.Rows[0].NewName = "PROD_09";
        draft.Number();
        Assert.Equal(["PROD_09", "PROD_10", "PROD_11"], draft.Rows.Select(r => r.NewName));
        draft.Rows[0].NewName = " ";
        Assert.False(draft.CanNumber);
    });

    [Fact]
    public void FoldersWithAReservedNameStopTheErase() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var (list, draft) = await Open(pc);
        await draft.Refresh();
        list.Folders.Add(new Folder("AUX"));
        Assert.True(draft.CanErase);
        draft.AddsFolders = true;
        Assert.False(draft.CanErase);
    });

    /// <summary>exFAT has no indexing setting. The choice comes back with NTFS.</summary>
    [Fact]
    public void IndexingIsOnlyForNtfs() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Drive(volumes: Volume()));
        var (_, draft) = await Open(pc);
        Assert.Equal((false, false), (draft.CanTurnIndexingOff, draft.IndexingOff));
        draft.Format = DiskFormat.Ntfs;
        Assert.Equal((true, true), (draft.CanTurnIndexingOff, draft.IndexingOff));
        draft.IndexingOff = false;
        draft.Format = DiskFormat.ExFat;
        draft.Format = DiskFormat.Ntfs;
        Assert.False(draft.IndexingOff);
    });
}
