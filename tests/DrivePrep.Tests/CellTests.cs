using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

/// <summary>What the cells of a line show, and which button is next to it.</summary>
public class CellTests
{
    static DriveItem With(Drive drive, Action<DriveItem>? change = null)
    {
        var item = new DriveItem(drive);
        change?.Invoke(item);
        return item;
    }

    static readonly Volume Unmounted = Volume("B", used: null, letter: null, filesystem: "NTFS", size: 500 * GB);

    [Fact]
    public void AFailureShowsWhyAndKeepsItsButton()
    {
        var item = With(Drive(volumes: Unmounted), i => i.Trouble = new("Couldn’t mount", "No letter is free"));
        Assert.Equal(new StatusLine("Couldn’t mount", Tone.Bad, StatusIcon.Bad, "No letter is free", "No letter is free", RowAction.Mount), item.Status);
        item = With(Drive(volumes: Volume() with { LeftoverBytes = new(20 * GB) }), i => i.Trouble = new("Couldn’t remove", "Still in use"));
        Assert.Equal(RowAction.RemoveLeftover, item.Status?.Action);
    }

    [Fact]
    public void EveryStatusHasItsLook()
    {
        static void Looks(Tone tone, StatusIcon icon, RowAction action, DriveItem item)
        {
            var status = Assert.IsType<StatusLine>(item.Status);
            Assert.Equal((item.StatusWords, tone, icon, action), (status.Words, status.Tone, status.Icon, status.Action));
        }
        var plain = Drive(volumes: Volume());
        Assert.Null(With(plain).Status);
        Looks(Tone.Plain, StatusIcon.Lock, RowAction.None, With(Drive(volumes: Unmounted), i => i.IsProtected = true));
        Looks(Tone.Sub, StatusIcon.Drive, RowAction.None, With(plain, i => i.IsMounting = true));
        Looks(Tone.Sub, StatusIcon.Eject, RowAction.None, With(plain, i => i.IsEjecting = true));
        Looks(Tone.Sub, StatusIcon.Trash, RowAction.None, With(plain, i => i.IsRemovingLeftover = true));
        Looks(Tone.Plain, StatusIcon.None, RowAction.None, With(plain, i => i.Stage = new Stage.Working(new(PrepStage.Erasing))));
        Looks(Tone.Warn, StatusIcon.Warn, RowAction.None, With(plain with { State = DriveState.Offline }));
        Looks(Tone.Warn, StatusIcon.Lock, RowAction.None, With(Drive(volumes: Volume(used: null, filesystem: "BitLocker") with { IsLocked = true })));
        Looks(Tone.Sub, StatusIcon.None, RowAction.Mount, With(Drive(volumes: Unmounted)));
        Looks(Tone.Good, StatusIcon.Good, RowAction.None, With(plain, i => i.Stage = new Stage.Done("Ready", [])));
        Looks(Tone.Warn, StatusIcon.NoAccess, RowAction.None, With(Drive(volumes: Volume() with { IsDenied = true })));
        Looks(Tone.Sub, StatusIcon.None, RowAction.RemoveLeftover, With(Drive(volumes: Volume() with { LeftoverBytes = new(20 * GB) })));

        var warned = With(plain, i => i.Stage = new Stage.Done("Ready", ["Indexing is still on", "2 folders are missing"]));
        Looks(Tone.Warn, StatusIcon.Warn, RowAction.None, warned);
        Assert.Equal("Indexing is still on\n2 folders are missing", warned.Status?.Hover);
    }

    [Fact]
    public void AVolumeSaysWhatIsTrueAboutIt()
    {
        var main = Volume("A", 640 * GB, size: 1500 * GB);
        var item = With(Drive(size: 2 * TB, volumes: [main, Unmounted]));
        Assert.Equal("640 GB of 1.5 TB", main.UsedWords());
        Assert.Equal("Unread, 500 GB", Unmounted.UsedWords());
        Assert.Equal("Empty, 1 TB", Volume().UsedWords());
        Assert.Equal("Unread, 1 TB", (Volume() with { IsDenied = true }).UsedWords());

        Assert.Equal("Mounted", item.StatusOf(main).Words);
        Assert.Equal((RowAction.Mount, true), (item.StatusOf(Unmounted).Action, item.StatusOf(Unmounted).IsActionOn));
        item.IsMounting = true;
        item.MountingVolume = Unmounted.Id;
        Assert.Equal("Mounting", item.StatusOf(Unmounted).Words);
        Assert.Null(item.Status);   // the line of the drive leaves it to the volume
        item.IsMounting = false;
        item.IsEjecting = true;
        Assert.False(item.StatusOf(Unmounted).IsActionOn);
        item.IsProtected = true;
        Assert.Equal(("Not mounted", RowAction.None), (item.StatusOf(Unmounted).Words, item.StatusOf(Unmounted).Action));
        Assert.Equal("BitLocker locked", item.StatusOf(Volume(used: null) with { IsLocked = true }).Words);
        Assert.Equal("No access", item.StatusOf(Volume() with { IsDenied = true }).Words);
    }

    /// <summary>With a letter, Windows would offer to format it.</summary>
    [Fact]
    public void AMacVolumeHasNoMountButton()
    {
        var mac = Volume("", used: null, letter: null, filesystem: "APFS") with { CanHaveLetter = false };
        Assert.Equal(RowAction.None, With(Drive(volumes: [Volume(), mac])).StatusOf(mac).Action);
        Assert.Null(With(Drive(volumes: mac)).Status);
    }

    [Fact]
    public void ALiveSpeedIsMarked()
    {
        var item = With(Drive(volumes: Volume()));
        Assert.Equal((null, false), (item.WriteNow.MBps, item.WriteNow.IsLive));
        var start = new DateTime(2026, 1, 1);
        item.Trace = new SpeedTrace(new(1000 * 1_000_000L));
        item.Stage = new Stage.Working(new(PrepStage.Writing));
        for (var n = 0; n <= 10; n++) item.Advance(new(PrepStage.Writing, n / 10.0), start.AddSeconds(n));
        Assert.True(item.WriteNow.IsLive);
        Assert.Equal(100, item.WriteNow.MBps ?? 0, 1);
        Assert.Null(item.ReadNow.MBps);
        for (var n = 0; n <= 2; n++) item.Advance(new(PrepStage.Reading, n / 10.0), start.AddSeconds(11 + n * 0.5));
        Assert.Equal((100.0, false), (Math.Round(item.WriteNow.MBps ?? 0), item.WriteNow.IsLive));
        Assert.Equal((200.0, true), (Math.Round(item.ReadNow.MBps ?? 0), item.ReadNow.IsLive));
        item.Trace = null;
        item.Speed = new(372, 987, [], Bytes.Zero);
        Assert.Equal((372.0, 987.0, false), (item.WriteNow.MBps, item.ReadNow.MBps, item.WriteNow.IsLive));
    }

    [Theory]
    [InlineData(12.4, "12 sec")]
    [InlineData(59.7, "1 min")]
    [InlineData(250, "4 min")]
    [InlineData(4800, "1 hr, 20 min")]
    [InlineData(7200, "2 hr")]
    public void TimeLeftIsShort(double seconds, string words) => Assert.Equal(words, TimeText.For(seconds));

    [Fact]
    public void TheBarIsNeverWiderThanItsTrack()
    {
        Assert.Equal(0.812, With(Drive(volumes: Volume(used: 812 * GB))).Fullness, 3);
        Assert.Equal(1, With(Drive(volumes: Volume(used: 2 * TB))).Fullness);
        Assert.Equal(0, With(Drive(size: 0, volumes: Volume(used: 1))).Fullness);
    }
}
