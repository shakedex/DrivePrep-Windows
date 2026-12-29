namespace PrepKit.Tests;

public class DriveTests
{
    static Volume Vol(string id, long? used, string fs = "exFAT", char? letter = 'E', long size = 1_000_000_000_000) =>
        new(new(id), id, letter, fs, new(size), used is { } bytes ? new(bytes) : null, true);
    static Drive With(params Volume[] volumes) => new("d", "T7", new(2_000_398_934_016), "USB", null, [.. volumes]);

    [Fact]
    public void EmptyNeedsEveryVolumeToBeRead()
    {
        Assert.True(With(Vol("A", 4_000_000)).IsEmpty);
        Assert.False(With(Vol("A", 0), Vol("B", null)).IsEmpty);
        Assert.False(With().IsEmpty);
        Assert.False((With(Vol("A", 0)) with { IsFullyRead = false }).IsEmpty);
        Assert.False(With(Vol("A", 0) with { IsDenied = true }).IsEmpty);
    }

    [Fact]
    public void AMacLockedOrUnknownDriveIsNeverEmptyOrWithoutVolumes()
    {
        Drive[] drives =
        [
            With(Vol("A", null, "APFS", null)),
            With(Vol("A", null, "BitLocker") with { IsLocked = true }),
            With() with { HasPartitionTable = false },
            With() with { IsFullyRead = false },
        ];
        foreach (var drive in drives)
        {
            Assert.False(drive.IsEmpty);
            Assert.False(drive.HoldsNoVolumes);
            Assert.True(drive.HasUnread);
        }
        Assert.True(With().HoldsNoVolumes);
        Assert.False(With().HasUnread);
    }

    [Fact]
    public void AFreshLargeNtfsVolumeIsEmptyOnlyWhenNoFileWasFound()
    {
        Assert.False(With(Vol("A", 180_000_000, "NTFS")).IsEmpty);
        Assert.True(With(Vol("A", 180_000_000, "NTFS") with { HoldsNoFiles = true }).IsEmpty);
    }

    [Fact]
    public void TheEmptyLimitIsForTheWholeDrive()
    {
        Assert.False(With(Vol("A", 60_000_000), Vol("B", 60_000_000)).IsEmpty);
        Assert.True(With(Vol("A", 60_000_000), Vol("B", 60_000_000)).HasFiles);
        Assert.False(With(Vol("A", 100_000_000)).HasFiles);
        Assert.True(With(Vol("A", 100_000_001)).HasFiles);
    }

    [Theory]
    [InlineData(12_000_000, "USB 1.1, 12 Mb/s", true)]
    [InlineData(480_000_000, "USB 2, 480 Mb/s", true)]
    [InlineData(5_000_000_000, "USB 3, 5 Gb/s", false)]
    [InlineData(10_000_000_000, "USB 3.2, 10 Gb/s", false)]
    [InlineData(20_000_000_000, "USB 3.2, 20 Gb/s", false)]
    [InlineData(40_000_000_000, "USB4, 40 Gb/s", false)]
    public void ConnectionSaysTheSpeedInUse(long bits, string words, bool slow)
    {
        var drive = With() with { Link = new Link(bits) };
        Assert.Equal(words, drive.Connection);
        Assert.Equal(slow, drive.IsSlowLink);
    }

    [Theory]
    [InlineData("NVMe", true, "Thunderbolt")]
    [InlineData("NVMe", false, "NVMe")]
    [InlineData("USB", false, "USB")]
    [InlineData("", false, "Unknown")]
    public void AConnectionIsNeverGuessed(string bus, bool thunderbolt, string words)
    {
        var drive = With() with { Bus = bus, Link = new Link(Thunderbolt: thunderbolt) };
        Assert.Equal(words, drive.Connection);
        Assert.False(drive.IsSlowLink);
    }

    [Theory]
    [InlineData(2_000_398_934_016, "2 TB")]
    [InlineData(1_500_000_000_000, "1.5 TB")]
    [InlineData(812_000_000_000, "812 GB")]
    [InlineData(999_960_000_000, "1 TB")]
    [InlineData(999_400_000_000, "999 GB")]
    [InlineData(9_970_000_000, "10 GB")]
    [InlineData(4_000_000, "4 MB")]
    [InlineData(1_200, "1.2 KB")]
    [InlineData(0, "0 KB")]
    public void SizesAreDecimal(long bytes, string words) => Assert.Equal(words, ByteText.For(new(bytes)));

    [Fact]
    public void MainVolumeIsTheLargestMountedOne()
    {
        var small = Vol("small", 0, letter: 'E', size: 10);
        var large = Vol("large", 0, letter: 'F', size: 20);
        var hidden = Vol("hidden", null, letter: null, size: 30);
        Assert.Equal("large", With(small, large, hidden).MainVolume?.Id.Value);
        Assert.Equal("hidden", With(hidden, small with { Letter = null }).MainVolume?.Id.Value);
        Assert.Null(With().MainVolume);
    }

    [Fact]
    public void AnotherDriveOnTheSamePortIsNotTheSameDevice()
    {
        var drive = With() with { Link = new Link(Serial: "S1") };
        Assert.True(drive.IsSameDevice(With(Vol("A", 5)) with { Link = new Link(480_000_000, Serial: "S1") }));
        Assert.False(drive.IsSameDevice(drive with { Id = "e" }));
        Assert.False(drive.IsSameDevice(drive with { Size = new(1) }));
        Assert.False(drive.IsSameDevice(drive with { Model = "T9" }));
        Assert.False(drive.IsSameDevice(drive with { Link = new Link(Serial: "S2") }));
    }

    [Fact]
    public void SlowdownIsFoundOnlyWhenTheDriveReallyDrops()
    {
        var gb = Bytes.GB;
        Assert.Null(new SpeedResult(900, 950, [.. Enumerable.Repeat(900.0, 100)], gb).Slowdown);
        Assert.Null(new SpeedResult(880, 950, [.. Enumerable.Range(0, 100).Select(n => n % 7 == 0 ? 700.0 : 910.0)], gb).Slowdown);
        var cliff = new SpeedResult(560, 950, [.. Enumerable.Repeat(950.0, 48), .. Enumerable.Repeat(195.0, 52)], gb).Slowdown;
        Assert.Equal((48 * gb, 195.0), cliff);
        Assert.Null(new SpeedResult(560, 950, [900, 900, 100, 100, 100], gb).Slowdown);
    }
}
