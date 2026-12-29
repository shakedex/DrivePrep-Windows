using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

/// <summary>What one line of the table says about a drive.</summary>
public class DriveItemTests
{
    static string Used(Drive drive) => new DriveItem(drive).UsedWords;

    [Fact]
    public void UsedWordsNeverSayMoreThanIsKnown()
    {
        Assert.Equal("Empty, 2 TB", Used(Drive(size: 2 * TB, volumes: Volume(used: 4_000_000))));
        Assert.Equal("812 GB of 4 TB", Used(Drive(size: 4 * TB, volumes: Volume(used: 812 * GB))));
        Assert.Equal("No volumes, 2 TB", Used(Drive(size: 2 * TB)));
        Assert.Equal("Unread, 4 TB", Used(Drive(size: 4 * TB, volumes: Volume(used: null, letter: null, filesystem: "APFS"))));
        Assert.Equal("Unread, 4 TB", Used(Drive(size: 4 * TB, volumes: Volume(used: null, filesystem: "BitLocker") with { IsLocked = true })));
        Assert.Equal("Unread, 4 TB", Used(Drive(size: 4 * TB) with { HasPartitionTable = false }));
        Assert.Equal("Unread, 1 TB", Used(Drive(volumes: Volume()) with { IsFullyRead = false }));
        Assert.Equal("640 GB + unread", Used(Drive(volumes: Volume(used: 640 * GB)) with { IsFullyRead = false }));
        Assert.Equal("Unread, 1 TB", Used(Drive(volumes: Volume() with { IsDenied = true })));
    }

    [Theory]
    [InlineData(DriveState.Offline)]
    [InlineData(DriveState.NotResponding)]
    [InlineData(DriveState.CannotBeRead)]
    public void ADriveThatDoesNotAnswerIsNeverEmpty(DriveState state)
    {
        Assert.Equal("Unread, 1 TB", Used(Drive() with { State = state }));
        Assert.Equal("Unread, 1 TB", Used(Drive(volumes: Volume()) with { State = state }));
    }

    [Fact]
    public void ALargeNtfsDriveWithoutFilesIsEmpty()
    {
        var fresh = Volume(used: 250_000_000, filesystem: "NTFS");
        Assert.Equal("250 MB of 1 TB", Used(Drive(volumes: fresh)));
        Assert.Equal("Empty, 1 TB", Used(Drive(volumes: fresh with { HoldsNoFiles = true })));
    }

    [Fact]
    public void EveryStatusHasItsWords()
    {
        static void Says(string? words, Action<DriveItem>? change = null, Drive? drive = null)
        {
            var item = new DriveItem(drive ?? Drive(volumes: Volume()));
            change?.Invoke(item);
            Assert.Equal(words, item.StatusWords);
        }
        Says(null);
        Says("Protected", i => { i.IsProtected = true; i.IsMounting = true; });
        Says("Mounting", i => i.IsMounting = true);
        Says("Ejecting", i => i.IsEjecting = true);
        Says("Removing", i => i.IsRemovingLeftover = true);
        foreach (var (stage, words) in new[]
        {
            (PrepStage.Checking, "Starting"), (PrepStage.Erasing, "Erasing"), (PrepStage.Renaming, "Renaming"),
            (PrepStage.Indexing, "Indexing off"), (PrepStage.Folders, "Folders"), (PrepStage.Verifying, "Checking"),
            (PrepStage.WaitingForSpeedTest, "Waiting"), (PrepStage.Writing, "Writing"), (PrepStage.Reading, "Reading"),
        })
            Says(words, i => i.Stage = new Stage.Working(new(stage)));
        Says("Couldn’t erase", i => i.Trouble = new("Couldn’t erase"));
        Says("Still protected", i => { i.IsProtected = true; i.Trouble = new("Still protected"); });
        Says("Not mounted", drive: Drive(volumes: Volume(letter: null, used: null)));
        Says("Ready", i => i.Stage = new Stage.Done("Ready", []));
        Says("Name is B", i => i.Stage = new Stage.Done("Ready", ["Name is B"]));
        Says("No access", drive: Drive(volumes: Volume() with { IsDenied = true }));
        Says("BitLocker locked", drive: Drive(volumes: Volume(used: null, filesystem: "BitLocker") with { IsLocked = true }));
        Says("Offline", drive: Drive() with { State = DriveState.Offline });
        Says("Read-only", drive: Drive(volumes: Volume()) with { State = DriveState.ReadOnly });
        Says("Not responding", drive: Drive() with { State = DriveState.NotResponding });
        Says("Can’t be read", drive: Drive() with { State = DriveState.CannotBeRead });
        Says("20 GB test file", drive: Drive(volumes: Volume(used: 20 * GB) with { LeftoverBytes = new(20 * GB) }));
    }

    [Fact]
    public void AnOfflineDriveIsNotReady()
    {
        var item = new DriveItem(Drive() with { State = DriveState.Offline }) { Stage = new Stage.Done("Ready", []) };
        Assert.Equal("Offline", item.StatusWords);
    }

    [Fact]
    public void ADriveWithSeveralVolumesIsNamedByItsModelWhenErased()
    {
        Assert.Equal("A", Item(Volume()).EraseTitle);
        var two = Item(Volume(), Volume("BACKUP", used: null, letter: null, filesystem: "NTFS", size: 1));
        Assert.Equal("Test SSD", two.EraseTitle);
        Assert.Equal(["A", "BACKUP"], two.VolumeLines.Select(v => v.Name));
        Assert.Empty(Item(Volume()).VolumeLines);
    }

    [Fact]
    public void AMacDriveIsNeverOfferedMount()
    {
        var item = Item(Volume("", used: null, letter: null, filesystem: "APFS") with { CanHaveLetter = false });
        Assert.False(item.CanMount);
        Assert.Null(item.StatusWords);
        Assert.True(item.CanFormat);
    }

    [Fact]
    public void ALockedBitLockerDriveCanBeFormattedButNotWorkedOn()
    {
        var item = Item(Volume("", used: null, letter: 'I', filesystem: "BitLocker") with { IsLocked = true });
        Assert.True(item.CanFormat);
        Assert.False(item.IsUsable);
    }

    [Theory]
    [InlineData(DriveState.Offline)]
    [InlineData(DriveState.ReadOnly)]
    [InlineData(DriveState.NotResponding)]
    [InlineData(DriveState.CannotBeRead)]
    public void ADriveThatDoesNotAnswerCanDoNothing(DriveState state)
    {
        var item = new DriveItem(Drive(volumes: [Volume(), Volume("B", used: null, letter: null)]) with { State = state });
        Assert.False(item.CanFormat);
        Assert.False(item.IsUsable);
        Assert.False(item.CanMount);
    }

    [Fact]
    public void OnlyAFreeMountedWritableDriveIsUsable()
    {
        Assert.True(Item(Volume()).IsUsable);
        Assert.False(Item(Volume(letter: null, used: null)).IsUsable);
        Assert.False(Item(Volume() with { Writable = false }).IsUsable);
        Assert.False(Item(Volume() with { IsDenied = true }).IsUsable);
        var item = Item(Volume());
        item.IsProtected = true;
        Assert.False(item.IsUsable || item.CanFormat || item.CanMount);
        item = Item(Volume());
        item.IsEjecting = true;
        Assert.False(item.CanFormat);
    }

    [Fact]
    public void ADifferentDriveOnTheSamePortIsNotTheSame()
    {
        var item = Item(Volume());
        Assert.True(item.IsSame(item.Drive));
        Assert.False(item.IsSame(Drive(serial: "B", volumes: Volume())));
    }

    [Fact]
    public void ADriveWhoseIdsAllChangedIsNotTheSameUnlessTheFormatIsOurs()
    {
        var before = Drive(volumes: Volume()) with { Ids = ["OLD"] };
        var after = before with { Ids = ["NEW"] };
        var item = new DriveItem(before);
        Assert.False(item.IsSame(after));
        Assert.True(item.IsSame(before with { Ids = ["OLD", "MORE"] }));
        Assert.True(item.IsSame(before with { Ids = [] }));
        item.Stage = new Stage.Working(new(PrepStage.Erasing));
        Assert.True(item.IsSame(after));
    }

    [Fact]
    public void ALineIsReadAsOneSentence()
    {
        Assert.Equal("A (E:), Test SSD, Empty, 1 TB, USB 3.2, 10 Gb/s", Item(Volume()).Spoken);
        Assert.Equal("No name, Test SSD …417P, No volumes, 1 TB, USB 3.2, 10 Gb/s, Protected",
            new DriveItem(Drive()) { SerialMark = "417P", IsProtected = true }.Spoken);
    }

    [Fact]
    public void EveryChangeIsTold()
    {
        var item = Item(Volume());
        var told = 0;
        item.PropertyChanged += (_, _) => told++;
        item.IsEjecting = true;
        item.IsEjecting = true;   // not a change
        item.Trouble = new("X");
        Assert.Equal(2, told);
    }
}
