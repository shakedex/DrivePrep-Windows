using System.Collections.Immutable;
using System.Security.AccessControl;
using System.Security.Principal;

namespace PrepKit.Tests;

public sealed class ProtectedDrivesTests : IDisposable
{
    const long Size = 4_000_787_030_016;

    readonly TemporaryFolder folder = new();
    readonly string path;
    readonly ProtectedDrives list;

    public ProtectedDrivesTests()
    {
        path = folder.File("protected.json");
        list = new ProtectedDrives(path) { Patience = TimeSpan.FromMilliseconds(200) };
    }

    public void Dispose() => folder.Dispose();

    static Drive A(string? serial = "S1", string? volume = "V1", string? partition = "P1", bool fullyRead = true, string name = "A") =>
        new("d", "T7", new(Size), "USB", new Link(Serial: serial), [new(new("v"), name, 'E', "exFAT", new(Size), fullyRead ? new Bytes(5) : null, true)])
        {
            Ids = [.. new[] { volume, partition }.OfType<string>()],
            IsFullyRead = fullyRead,
        };

    static PrepError ErrorOf(Action action) => Assert.Throws<PrepException>(action).Error;

    [Fact]
    public void AProtectedDriveIsCovered()
    {
        Assert.False(list.Now().Covers(A()));
        list.Protect(A());
        Assert.True(list.Now().Covers(A()));
        Assert.Equal(("A", "T7"), (list.Load().Single().Name, list.Load().Single().Model));
    }

    [Fact]
    public void ARenamedDriveStaysProtected()
    {
        list.Protect(A());
        Assert.True(list.Now().Covers(A(name: "OTHER")));
    }

    [Fact]
    public void AReformattedDriveStaysProtectedByItsSerial()
    {
        list.Protect(A());
        Assert.True(list.Now().Covers(A(volume: "V2", partition: "P2")));
    }

    [Fact]
    public void ADriveInAnotherEnclosureStaysProtectedByItsVolumes()
    {
        list.Protect(A());
        Assert.True(list.Now().Covers(A(serial: "S2")));
        Assert.True(list.Now().Covers(A(serial: null)));
    }

    [Fact]
    public void AnotherDriveOfTheSameModelIsNotProtected()
    {
        list.Protect(A());
        Assert.False(list.Now().Covers(A("S2", "V2", "P2")));
    }

    [Fact]
    public void ADriveThatCannotBeToldApartCountsAsProtected()
    {
        list.Protect(A(volume: null, partition: null));
        Assert.True(list.Now().Covers(A(serial: null)));
        Assert.True(list.Now().Covers(A("S2", "V2", "P2", fullyRead: false)));
    }

    [Fact]
    public void AMacDriveOfTheSameSizeIsNotLockedForGood()
    {
        list.Protect(A());
        var mac = A("S2", null, "P2") with { Volumes = [new(new("m"), "", null, "APFS", new(Size), null, false)] };
        Assert.True(mac.HasUnread);
        Assert.False(list.Now().Covers(mac));
        Assert.True(list.Now().Covers(mac with { IsFullyRead = false }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"name":"A"}]""")]
    [InlineData("""[{"name":"A","model":"T7","identity":null}]""")]
    [InlineData("""[{"name":"A","model":"T7","identity":{"size":1,"serial":"S"}}]""")]
    [InlineData("""[{"name":"A","model":"T7","identity":{"size":1,"serial":"S","ids":[null]}}]""")]
    [InlineData("""[{"name":"A","model":"T7","identity":{"size":1,"serial":"S","ids":[]},"exceptions":[null]}]""")]
    public void ABrokenListProtectsEveryDriveAndIsLeftAlone(string broken)
    {
        File.WriteAllText(path, broken);
        Assert.True(list.Now().IsUnreadable);
        Assert.True(list.Now().Covers(A()));
        Assert.Equal(PrepError.ListUnreadable, ErrorOf(() => list.Protect(A())));
        Assert.Equal(PrepError.ListUnreadable, ErrorOf(() => list.Unprotect(A())));
        Assert.Equal(PrepError.ListUnreadable, ErrorOf(() => list.Follow(A(), A("S2", "V2", "P2"))));
        Assert.Equal(broken, File.ReadAllText(path));
    }

    [Fact]
    public void AListWithoutExceptionsLoads()
    {
        File.WriteAllText(path, $$$"""[{"name":"A","model":"T7","identity":{"size":{{{Size}}},"serial":"S1","ids":["P1","V1"]}}]""");
        Assert.False(list.Now().IsUnreadable);
        Assert.True(list.Now().Covers(A()));
        Assert.False(list.Now().Covers(A("S2", "V2", "P2")));
    }

    [Fact]
    public void AListWithoutPermissionProtectsEveryDrive()
    {
        list.Protect(A());
        var file = new FileInfo(path);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException(), FileSystemRights.ReadData, AccessControlType.Deny);
        var security = file.GetAccessControl();
        security.AddAccessRule(rule);
        file.SetAccessControl(security);
        try
        {
            Assert.True(list.Now().IsUnreadable);
            Assert.True(list.Now().Covers(A("S2", "V2", "P2")));
        }
        finally
        {
            security.RemoveAccessRule(rule);
            file.SetAccessControl(security);
        }
        Assert.False(list.Now().Covers(A("S2", "V2", "P2")));
    }

    [Fact]
    public void AListHeldByAnotherProgramIsNotChanged()
    {
        list.Protect(A());
        var before = File.ReadAllText(path);
        using (File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(PrepError.Failed, ErrorOf(() => list.Unprotect(A())));
            Assert.Equal(PrepError.Failed, ErrorOf(() => list.Protect(A("S2", "V2", "P2"))));
        }
        Assert.Equal(before, File.ReadAllText(path));
        Assert.True(list.Now().Covers(A()));
    }

    [Fact]
    public void AnotherUserOfThisComputerCanChangeTheList()
    {
        var shared = new ProtectedDrives(folder.File(@"DrivePrep\protected.json"));
        shared.Protect(A());
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var rights = new FileInfo(shared.File).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Where(r => r.IdentityReference == users && r.AccessControlType == AccessControlType.Allow)
            .Aggregate(default(FileSystemRights), (all, rule) => all | rule.FileSystemRights);
        Assert.Equal(FileSystemRights.Modify, rights & FileSystemRights.Modify);
    }

    [Fact]
    public void UnprotectingLetsItBeUsedAgainAndKeepsTheOthers()
    {
        var second = A("S2", "V2", "P2");
        list.Protect(A());
        list.Protect(second);
        list.Unprotect(A());
        Assert.False(list.Now().Covers(A()));
        Assert.True(list.Now().Covers(second));
    }

    [Fact]
    public void ProtectingTwiceKeepsOneEntry()
    {
        list.Protect(A());
        list.Protect(A(name: "B"));
        Assert.Equal("B", list.Load().Single().Name);
    }

    [Fact]
    public void ADriveWithNothingToRecogniseItByCannotBeProtected()
    {
        Assert.Equal(PrepError.CannotIdentify, ErrorOf(() => list.Protect(A(null, null, null))));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void UnprotectingATwinWithTheSameSerialKeepsTheOther()
    {
        var mine = A();
        var twin = A(volume: "V2", partition: "P2");
        list.Protect(mine);
        Assert.True(list.Now().Covers(twin));
        list.Unprotect(twin);
        Assert.False(list.Now().Covers(twin));
        Assert.True(list.Now().Covers(mine));
        Assert.True(list.Now().Covers(A(volume: "V3", partition: "P3")));   // the protected drive, formatted elsewhere
        list.Protect(twin);
        Assert.True(list.Now().Covers(twin));
        list.Unprotect(twin);
        Assert.False(list.Now().Covers(twin));
        list.Unprotect(mine);
        Assert.Empty(list.Load());
    }

    [Fact]
    public void UnprotectingAPartlyReadDriveKeepsTheOther()
    {
        var other = A("S2", null, "P2", fullyRead: false);
        list.Protect(A());
        Assert.True(list.Now().Covers(other));
        list.Unprotect(other);
        Assert.False(list.Now().Covers(other));
        Assert.True(list.Now().Covers(A()));
    }

    /// <summary>A drive that was copied whole has every ID of the first. Only the serials differ.</summary>
    [Fact]
    public void UnprotectingACopyKeepsTheOriginal()
    {
        var (original, copy) = (A(), A("S2"));
        list.Protect(original);
        Assert.True(list.Now().Covers(copy));   // when unsure
        list.Unprotect(copy);
        Assert.False(list.Now().Covers(copy));
        Assert.True(list.Now().Covers(original));
        list.Protect(copy);
        Assert.True(list.Now().Covers(copy));
        list.Unprotect(original);
        Assert.False(list.Now().Covers(original));
        Assert.True(list.Now().Covers(copy));
    }

    [Fact]
    public void ADriveThatCannotBeToldApartStaysProtected()
    {
        var unread = A(volume: null, partition: null, fullyRead: false);   // may be the protected drive, identified only by its serial
        list.Protect(A());
        Assert.Equal(PrepError.NotFullyRead, ErrorOf(() => list.Unprotect(unread)));
        Assert.Equal(PrepError.CannotIdentify, ErrorOf(() => list.Unprotect(A(null, null, null))));
        Assert.True(list.Now().Covers(A()));
        Assert.True(list.Now().Covers(unread));
    }

    [Fact]
    public void ABlankTwinCanBeUnprotectedButAnUnreadDriveIsNotTakenForIt()
    {
        var blank = A(volume: null, partition: null);
        list.Protect(A());
        list.Unprotect(blank);
        Assert.False(list.Now().Covers(blank));
        Assert.True(list.Now().Covers(A()));
        Assert.True(list.Now().Covers(blank with { IsFullyRead = false }));
    }

    /// <summary>Unprotected by hand, then formatted here: it must not lock itself again, and the other must stay locked.</summary>
    [Theory]
    [InlineData("V2", "P2")]
    [InlineData(null, null)]
    public void AnUnprotectedDriveStaysSoAfterAFormat(string? volume, string? partition)
    {
        var before = A(volume: volume, partition: partition);
        var after = A(volume: "V9", partition: "P9");
        list.Protect(A());
        list.Unprotect(before);
        Assert.True(list.Now().Covers(after));
        list.Follow(before, after);
        Assert.False(list.Now().Covers(after));
        Assert.True(list.Now().Covers(A()));
    }

    [Fact]
    public void FollowingADriveWithoutAnExceptionChangesNothing()
    {
        list.Protect(A());
        var before = File.ReadAllText(path);
        list.Follow(A("S2", "V2", "P2"), A("S2", "V9", "P9"));
        list.Follow(A(), A(volume: "V9", partition: "P9"));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public async Task ProtectingManyAtOnceLosesNone()
    {
        list.Patience = TimeSpan.FromSeconds(20);
        await Task.WhenAll(Enumerable.Range(0, 40).Select(n =>
            Task.Run(() => new ProtectedDrives(path) { Patience = list.Patience }.Protect(A($"{n}", $"V{n}", $"P{n}")))));
        Assert.Equal(40, list.Load().Length);
        Assert.Equal([Path.GetFileName(path), Path.GetFileName(path) + ".lock"],
            Directory.GetFiles(folder.Path).Select(Path.GetFileName).Order());
    }
}
