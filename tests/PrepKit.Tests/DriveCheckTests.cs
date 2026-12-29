namespace PrepKit.Tests;

public sealed class DriveCheckTests : IDisposable
{
    readonly TemporaryFolder folder = new();
    readonly ProtectedDrives list;

    public DriveCheckTests() => list = new ProtectedDrives(folder.File("protected.json"));
    public void Dispose() => folder.Dispose();

    static Volume Vol(string id = "v", long? used = 5, string name = "PROD_A") => new(new(id), name, 'E', "exFAT", new(900), used is { } bytes ? new(bytes) : null, true);
    static Drive D(string? serial = "S1", params string[] ids) =>
        new("d", "T7", new(1000), "USB", new Link(Serial: serial), [Vol()]) { Ids = [.. ids] };

    PrepError? Check(Drive selected, Drive now) => Run(() => DriveCheck.Verify(selected, now, list.Now()));
    PrepError? CheckFormat(Drive selected, Drive now) => Run(() => DriveCheck.VerifyForFormat(selected, now, list.Now()));
    static PrepError? Run(Action check)
    {
        try { check(); return null; }
        catch (PrepException error) { return error.Error; }
    }

    [Fact]
    public void TheSameDrivePasses()
    {
        Assert.Null(Check(D("S1", "P1"), D("S1", "P1")));
        Assert.Null(CheckFormat(D("S1", "P1"), D("S1", "P1")));
    }

    [Fact] public void ARenamedDrivePasses() => Assert.Null(Check(D("S1", "P1"), D("S1", "P1") with { Volumes = [Vol(name: "OTHER")] }));

    [Fact]
    public void AnotherSizeModelOrSerialIsRefused()
    {
        var drive = D("S1", "P1");
        Assert.Equal(PrepError.DriveChanged, Check(drive, drive with { Size = new(1001) }));
        Assert.Equal(PrepError.DriveChanged, Check(drive, drive with { Model = "T9" }));
        Assert.Equal(PrepError.DriveChanged, Check(drive, D("S2", "P1")));
        Assert.Equal(PrepError.DriveChanged, Check(drive, D(null, "P1")));
        Assert.Equal(PrepError.DriveChanged, Check(drive, drive with { Id = "e" }));
    }

    [Fact] public void ATwinWithTheSameSerialSwappedInIsRefused() => Assert.Equal(PrepError.DriveChanged, Check(D("S1", "P1"), D("S1", "P2")));
    [Fact] public void ATwinWithoutSerialsSwappedInIsRefused() => Assert.Equal(PrepError.DriveChanged, Check(D(null, "P1"), D(null, "P2")));
    [Fact]
    public void ABlankDriveThatIsNoLongerBlankIsRefused()
    {
        Assert.Null(Check(D("S1"), D("S1")));
        Assert.Equal(PrepError.DriveChanged, Check(D("S1"), D("S1", "P1")));
        Assert.Equal(PrepError.DriveChanged, Check(D("S1", "P1"), D("S1")));
        Assert.Equal(PrepError.DriveChanged, Check(D(null), D(null, "P1")));
    }

    [Fact]
    public void AnotherCardInTheSameReaderIsRefused()
    {
        var card = D("S1", "P1") with { MediaChanges = 3 };
        Assert.Null(Check(card, card));
        Assert.Equal(PrepError.DriveChanged, Check(card, card with { MediaChanges = 4 }));
        Assert.Equal(PrepError.DriveChanged, Run(() => DriveCheck.VerifyForEject(card, card with { MediaChanges = 4 }, list.Now())));
    }

    [Fact]
    public void ADriveThatLostItsPartitionTableIsNotErased()
    {
        var blank = D("S1") with { Volumes = [] };
        Assert.Null(CheckFormat(blank, blank));
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(blank, blank with { HasPartitionTable = false }));
        Assert.Null(CheckFormat(blank with { HasPartitionTable = false }, blank with { HasPartitionTable = false }));
    }

    /// <summary>The helper may look into a volume that the window may not.</summary>
    [Fact]
    public void AVolumeShownAsNoAccessCanBeErased()
    {
        var shown = D("S1", "P1") with { Volumes = [Vol(used: null) with { IsDenied = true }] };
        Assert.Null(CheckFormat(shown, D("S1", "P1", "vol:1") with { Volumes = [Vol(used: 900_000_000_000)] }));
        // Without a partition table the volume is all there is to know it by.
        Assert.Null(CheckFormat(shown with { Ids = [] }, D("S1", "vol:1") with { Volumes = [Vol(used: 900_000_000_000)] }));
        Assert.Equal(PrepError.DriveChanged, CheckFormat(shown with { Ids = [] }, D("S1", "vol:1") with { Volumes = [Vol("other", 900_000_000_000)] }));
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(shown, shown with { Volumes = [Vol(used: 5), Vol("new", 900_000_000_000)] }));
    }

    [Fact]
    public void AProtectedDriveIsRefused()
    {
        list.Protect(D("S1", "P1"));
        Assert.Equal(PrepError.Protected, Check(D("S1", "P1"), D("S1", "P1")));
        Assert.Equal(PrepError.Protected, CheckFormat(D("S1", "P1"), D("S1", "P1")));
        Assert.Null(Check(D("S2", "P2"), D("S2", "P2")));
    }

    [Fact]
    public void AnUnreadableListRefusesEveryDrive()
    {
        File.WriteAllText(list.File, "{");
        Assert.Equal(PrepError.ListUnreadable, Check(D("S1", "P1"), D("S1", "P1")));
    }

    [Theory]
    [InlineData(DriveState.NotResponding, PrepError.NotFullyRead)]
    [InlineData(DriveState.CannotBeRead, PrepError.NotFullyRead)]
    [InlineData(DriveState.Offline, PrepError.Offline)]
    [InlineData(DriveState.ReadOnly, PrepError.ReadOnly)]
    public void ADriveThatCannotBeWorkedOnIsRefused(DriveState state, PrepError error) =>
        Assert.Equal(error, Check(D("S1", "P1"), D("S1", "P1") with { State = state }));

    [Theory]
    [InlineData(DriveState.Offline, null)]
    [InlineData(DriveState.ReadOnly, null)]
    [InlineData(DriveState.NotResponding, PrepError.NotFullyRead)]
    public void AnOfflineOrReadOnlyDriveCanStillBeEjected(DriveState state, PrepError? error)
    {
        var drive = D("S1", "P1") with { State = state };
        Assert.Equal(error, Run(() => DriveCheck.VerifyForEject(D("S1", "P1"), drive, list.Now())));
    }

    [Fact]
    public void EjectIsCheckedLikeEverythingElse()
    {
        Assert.Equal(PrepError.DriveChanged, Run(() => DriveCheck.VerifyForEject(D("S1", "P1"), D("S1", "P2"), list.Now())));
        list.Protect(D("S1", "P1"));
        Assert.Equal(PrepError.Protected, Run(() => DriveCheck.VerifyForEject(D("S1", "P1"), D("S1", "P1"), list.Now())));
    }

    [Fact]
    public void FilesThatArrivedSinceAreNotErased()
    {
        var drive = D("S1", "P1");
        Assert.Null(CheckFormat(drive, drive with { Volumes = [Vol(used: 100_000_005)] }));
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(drive, drive with { Volumes = [Vol(used: 100_000_006)] }));
        Assert.Null(Check(drive, drive with { Volumes = [Vol(used: 100_000_006)] }));
    }

    [Fact]
    public void AVolumeThatAppearedOrWentUnreadSinceIsNotErased()
    {
        var drive = D("S1", "P1");
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(drive, drive with { Volumes = [Vol(), Vol("new", null)] }));
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(drive, drive with { Volumes = [Vol(used: null)] }));
        Assert.Equal(PrepError.MoreThanShown, CheckFormat(drive, drive with { IsFullyRead = false }));
        var unread = drive with { Volumes = [Vol(used: null)] };
        Assert.Null(CheckFormat(unread, unread));
    }
}
