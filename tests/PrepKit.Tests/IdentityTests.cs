namespace PrepKit.Tests;

public class IdentityTests
{
    const string Efi = "C12A7328-F81F-11D2-BA4B-00A0C93EC93B";

    [Fact]
    public void TheEfiVolumeSerialIsNotUsedBecauseEveryMacWritesTheSame() =>
        Assert.Equal(["gpt:0A0B0C0D-0000-0000-0000-000000000001"], DriveIds.From(new(PartitionStyle.Gpt, 0,
            [new(Efi.ToLowerInvariant(), "0a0b0c0d-0000-0000-0000-000000000001", 20_480, new(209_715_200), 0x67E317ED, "FAT32")])));

    [Fact]
    public void AnIdThatDrivesCanShareIsNotUsed()
    {
        Assert.Empty(DriveIds.From(new(PartitionStyle.Mbr, 0, [new("07", null, 1_048_576, new(9))])));
        Assert.Empty(DriveIds.From(new(PartitionStyle.Mbr, 0x1234, [new("07", null, 0, new(9))])));
        Assert.Empty(DriveIds.From(new(PartitionStyle.Gpt, 0,
            [new("X", "00000000-0000-0000-0000-000000000000", 1, new(9), 0, "exFAT")])));
        Assert.Empty(DriveIds.From(new(PartitionStyle.None, 0x1234, [])));
    }

    [Fact]
    public void AWholeDriveVolumeStillGivesItsOwnId() =>
        Assert.Equal(["vol:exFAT:0000ABCD:9"],
            DriveIds.From(new(PartitionStyle.Mbr, 0x1234, [new("07", null, 0, new(9), 0xABCD, "exFAT")])));

    [Fact]
    public void PartitionsAndVolumesGiveIds() =>
        Assert.Equal(["mbr:00001234:1048576:9", "vol:exFAT:0000ABCD:9"],
            DriveIds.From(new(PartitionStyle.Mbr, 0x1234, [new("07", null, 1_048_576, new(9), 0xABCD, "exFAT")])).Order());

    static DriveIdentity Id(long size, string? serial, params string[] ids) => new(new(size), serial, [.. ids]);

    [Fact]
    public void MatchingFollowsTheMac()
    {
        Assert.Equal(Match.Same, Id(1, "A", "x").Match(Id(2, "B", "x", "y")));
        Assert.Equal(Match.SameSerial, Id(1, "A", "x").Match(Id(1, "A", "y")));
        Assert.Equal(Match.Different, Id(1, "A").Match(Id(2, "A")));
        Assert.Equal(Match.Different, Id(1, "A").Match(Id(1, "B")));
        Assert.Equal(Match.Different, Id(1, null, "x").Match(Id(1, null, "y")));
        Assert.Equal(Match.Unclear, Id(1, "A").Match(Id(1, null, "y")));
        Assert.Equal(Match.Unclear, Id(1, null).Match(Id(1, null)));
        Assert.Equal(Match.Different, Id(1, null).Match(Id(2, null)));
    }

    [Fact]
    public void AnEmptySerialIsNoSerial()
    {
        var drive = new Drive("d", "T7", new(1), "USB", new Link(Serial: ""), []);
        Assert.Null(DriveIdentity.Of(drive).Serial);
        Assert.Equal(Match.Unclear, Id(1, "").Match(Id(1, "")));
    }

    [Fact]
    public void TheSameIdsInAnotherOrderAreTheSameIdentity()
    {
        Assert.Equal(Id(1, "A", "x", "y"), Id(1, "A", "y", "x"));
        Assert.Equal(Id(1, "A", "x", "y").GetHashCode(), Id(1, "A", "y", "x").GetHashCode());
        Assert.NotEqual(Id(1, "A", "x"), Id(1, "A", "x", "y"));
    }
}
