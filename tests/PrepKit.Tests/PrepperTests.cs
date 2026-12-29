using System.Collections.Immutable;

namespace PrepKit.Tests;

public sealed class PrepperTests : IDisposable
{
    readonly TemporaryFolder folder = new();
    readonly ProtectedDrives list;
    readonly FakeDisk disk;
    readonly Drive drive;
    readonly List<PrepStage> stages = [];
    static readonly PrepOptions Format = new(DiskFormat.ExFat, "PROD_01", false, []);
    static readonly PrepOptions Keep = new(null, null, false, []);

    public PrepperTests()
    {
        list = new ProtectedDrives(folder.File("protected.json"));
        drive = new Drive("d", "T7", new(1000), "USB", new Link(Serial: "S1"), [new(new("v"), "OLD", 'E', "NTFS", new(900), new(5), true) { IndexingOff = false }]) { Ids = ["gpt:OLD"] };
        disk = new FakeDisk(drive);
    }
    public void Dispose() => folder.Dispose();

    PrepResult Run(PrepOptions options, string letters = "FGH", Drive? selected = null) =>
        new Prepper(disk, list) { Pause = TimeSpan.Zero }.Prepare(selected ?? drive, options, [.. letters], s => stages.Add(s.Stage));
    PrepException Fails(PrepOptions options, string letters = "FGH") => Assert.Throws<PrepException>(() => Run(options, letters));
    void AssertNothingChanged() => Assert.DoesNotContain(disk.Did, d => d is not ("lock" or "unlock"));

    // Formatting

    [Fact]
    public void AFormatDoesTheseStepsInThisOrder()
    {
        disk.Taken.Add('E');
        var result = Run(new(DiskFormat.Ntfs, "PROD_01", true, ["Footage", "Audio"]), "FG");
        Assert.Equal(["lock", "clear", "unlock", "gpt", "partition", "format Ntfs PROD_01", "letter F", "allow-letter", "indexing", "folders Footage,Audio"], disk.Did);
        Assert.Equal([PrepStage.Checking, PrepStage.Erasing, PrepStage.Indexing, PrepStage.Folders, PrepStage.Verifying], stages);
        Assert.Equal("PROD_01", result.VolumeName);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void ItKeepsTheLetterItHad()
    {
        Run(Format, "EFG");
        Assert.Contains("letter E", disk.Did);
    }

    [Fact]
    public void ALetterTheWindowCannotSeeAsFreeIsNeverUsed()
    {
        // E is a network drive of the user. This program can't see that by itself.
        Run(Format, "GH");
        Assert.Contains("letter G", disk.Did);
        Assert.DoesNotContain("letter E", disk.Did);
    }

    [Fact]
    public void ATakenLetterLeadsToTheNext()
    {
        disk.Taken.UnionWith("FG");
        Run(Format, "FGH");
        Assert.Equal('H', disk.Now?.Volumes[0].Letter);
    }

    [Fact]
    public void NoLetterLeftIsNotFinishedAndSaysWhy()
    {
        disk.Taken.UnionWith("FGH");
        var error = Fails(Format);
        Assert.Equal(PrepError.NotFinished, error.Error);
        Assert.Contains("No free drive letter", error.Message);
    }

    [Fact]
    public void ALetterWindowsGaveMeanwhileStays()
    {
        disk.WindowsGives = 'K';
        Run(Format);
        Assert.DoesNotContain(disk.Did, d => d.StartsWith("letter"));
    }

    [Fact]
    public void ABlankDriveNeedsNoClearing()
    {
        disk.Table = new(PartitionStyle.None, 0, []);
        disk.Now = drive with { Volumes = [], Ids = [], HasPartitionTable = false };
        Run(Format, selected: disk.Now);
        Assert.DoesNotContain("clear", disk.Did);
        Assert.Contains("gpt", disk.Did);
    }

    [Fact]
    public void ADriveWindowsSetUpByItselfMeanwhileIsMadeGpt()
    {
        disk.ComesBackAsMbr = true;
        Run(Format);
        Assert.Contains("gpt", disk.Did);
        Assert.Equal(PartitionStyle.Gpt, disk.Table.Style);
    }

    // Refusing

    [Theory]
    [InlineData(PrepError.Protected)]
    [InlineData(PrepError.ListUnreadable)]
    public void AProtectedDriveIsNotEvenLocked(PrepError expected)
    {
        if (expected == PrepError.Protected) list.Protect(drive); else File.WriteAllText(list.File, "{");
        foreach (var options in new[] { Format, Keep with { Name = "NEW" }, Keep with { IndexingOff = true } })
            Assert.Equal(expected, Fails(options).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void ADriveProtectedWhileItIsBeingLockedIsNotErased()
    {
        disk.At["lock"] = () => list.Protect(drive);
        Assert.Equal(PrepError.Protected, Fails(Format).Error);
        AssertNothingChanged();
    }

    [Fact]
    public void AnotherDriveInItsPlaceIsRefused()
    {
        disk.Now = drive with { Ids = ["gpt:OTHER"] };
        Assert.Equal(PrepError.DriveChanged, Fails(Format).Error);
        disk.Now = null;
        disk.Did.Clear();
        Assert.Equal(PrepError.DriveChanged, Fails(Format).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void FilesThatArrivedSinceStopAFormatButNotARename()
    {
        disk.Now = drive with { Volumes = [drive.Volumes[0] with { UsedBytes = new(500_000_000) }] };
        Assert.Equal(PrepError.MoreThanShown, Fails(Format).Error);
        AssertNothingChanged();
        Run(Keep with { Name = "NEW" });
    }

    [Fact]
    public void AnotherCardInTheReaderIsRefused()
    {
        // To Windows the reader is the same drive, with the same name, size and serial.
        var shown = drive with { Ids = [], Volumes = [], MediaChanges = 1 };
        disk.Now = shown with { MediaChanges = 2 };
        disk.Table = new(PartitionStyle.None, 0, []);
        Assert.Equal(PrepError.DriveChanged, Assert.Throws<PrepException>(() => Run(Format, selected: shown)).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void FilesCopiedWhileWaitingForTheirProgramAreNotErased()
    {
        disk.Waits = 1;
        disk.At["lock"] = () => disk.Now = drive with { Volumes = [drive.Volumes[0] with { UsedBytes = new(500_000_000) }] };
        Assert.Equal(PrepError.MoreThanShown, Fails(Format).Error);
        AssertNothingChanged();
    }

    [Fact]
    public void ADriveThatWasOnlyInUseForAMomentIsFormatted()
    {
        disk.Waits = 1;
        Run(Format);
        Assert.Equal(["lock", "unlock", "lock", "clear"], disk.Did.Take(4));
    }

    [Fact]
    public void ADriveThatIsUsedAgainAndAgainIsNotErased()
    {
        disk.Waits = int.MaxValue;
        Assert.Equal(PrepError.InUse, Fails(Format).Error);
        AssertNothingChanged();
    }

    [Fact]
    public void ANameIsOnlyGivenToTheVolumeThatWasShown()
    {
        // Another volume got a letter meanwhile, and is larger.
        disk.Now = drive with { Volumes = [drive.Volumes[0], new(new("w"), "FOOTAGE", 'F', "NTFS", new(5000), new(5), true)] };
        Assert.Equal(PrepError.DriveChanged, Fails(Keep with { Name = "NEW" }).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void ADriveInUseIsNotErased()
    {
        disk.At["lock"] = () => throw new PrepException(PrepError.InUse);
        Assert.Equal(PrepError.InUse, Fails(Format).Error);
        AssertNothingChanged();
    }

    [Theory]
    [InlineData("TOO_LONG_FOR_EXFAT")]
    [InlineData("")]
    [InlineData("A/B")]
    public void ABadNameIsRefusedBeforeAnything(string name)
    {
        Assert.Equal(PrepError.BadName, Fails(Format with { Name = name }).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void AFormatNeedsAName()
    {
        Assert.Equal(PrepError.BadName, Fails(Format with { Name = null }).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void ABadFolderIsRefusedBeforeErasing()
    {
        Assert.Equal(PrepError.Refused, Fails(Format with { Folders = [@"..\Windows"] }).Error);
        Assert.Equal(PrepError.BadName, Fails(Format with { Folders = ["CON"] }).Error);
        Assert.Empty(disk.Did);
    }

    // When something goes wrong

    [Fact]
    public void UnpluggedBeforeTheEraseChangesNothing()
    {
        disk.At["lock"] = disk.Unplug;
        Assert.Equal(PrepError.DriveChanged, Fails(Format).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void UnpluggedDuringTheEraseIsNotFinished()
    {
        disk.At["clear"] = disk.Unplug;
        Assert.Equal(PrepError.NotFinished, Fails(Format).Error);
    }

    [Theory]
    [InlineData("gpt")]
    [InlineData("partition")]
    [InlineData("format")]
    [InlineData("letter")]
    public void AnyFailureAfterTheEraseIsNotFinished(string step)
    {
        disk.At[step] = () => throw new PrepException(PrepError.InUse, log: "Windows said 6");
        var error = Fails(Format);
        Assert.Equal(PrepError.NotFinished, error.Error);
        Assert.Contains("Windows said 6", error.Log);
    }

    [Fact]
    public void AFormatThatWindowsRefusesOnceIsTriedAgain()
    {
        // Windows can return "invalid parameter" for a newly created partition and accept it on the next attempt.
        var refused = 0;
        disk.At["format"] = () => { if (refused++ == 0) throw new PrepException(PrepError.Failed, log: "MSFT_Volume.Format: 5"); };
        Assert.Empty(Run(Format).Warnings);
        Assert.Single(disk.Did, d => d.StartsWith("format"));
    }

    [Fact]
    public void AnErrorNobodyExpectedAfterTheEraseIsNotFinishedToo()
    {
        disk.At["format"] = () => throw new InvalidOperationException("boom");
        var error = Fails(Format);
        Assert.Equal(PrepError.NotFinished, error.Error);
        Assert.Contains("boom", error.Log);
    }

    [Fact]
    public void AFailedClearThatChangedNothingSaysSo()
    {
        disk.At["clear"] = () => throw new PrepException(PrepError.Failed, log: "Windows said 4");
        var error = Fails(Format);
        Assert.Equal(PrepError.Failed, error.Error);
        Assert.Contains("Windows said 4", error.Log);
        Assert.DoesNotContain("partition", disk.Did);
    }

    [Fact]
    public void AFailedClearThatChangedSomethingIsNotFinished()
    {
        disk.At["clear"] = () => { disk.Table = new(PartitionStyle.None, 0, []); throw new PrepException(PrepError.Failed); };
        Assert.Equal(PrepError.NotFinished, Fails(Format).Error);
    }

    [Fact]
    public void AClearThatOnlySaidItWorkedIsNotBelieved()
    {
        disk.ClearDoesNothing = true;
        Run(Format);
        Assert.Equal(["lock", "clear", "remove", "unlock"], disk.Did.Take(4));
    }

    [Fact]
    public void WhatCannotBeRemovedStopsTheFormat()
    {
        disk.ClearDoesNothing = disk.RemoveDoesNothing = true;
        Assert.Equal(PrepError.Failed, Fails(Format).Error);
        Assert.DoesNotContain("partition", disk.Did);
    }

    // Checking afterwards

    [Fact]
    public void WhatIsNotAsOrderedIsSaid()
    {
        disk.FormatsWrong = disk.IndexingStays = true;
        disk.Missing = 2;
        var result = Run(new(DiskFormat.Ntfs, "PROD_01", true, ["A", "B"]));
        Assert.Equal(["Format is FAT32", "Indexing is still on", "2 folders are missing"], result.Warnings);
    }

    [Fact]
    public void ANameThatDidNotTakeIsSaid()
    {
        disk.NameStays = true;
        Assert.Equal(["Name is OLD"], Run(Keep with { Name = "NEW" }).Warnings);
    }

    [Fact]
    public void ADriveThatCannotBeCheckedIsNotReady()
    {
        disk.WindowsGives = 'K';
        disk.At["allow-letter"] = () => disk.Now = null;
        var result = Run(Format);
        Assert.Equal(["Couldn’t check the drive"], result.Warnings);
        Assert.Null(result.After);
    }

    [Fact]
    public void ADriveThatDisappearsDuringTheFormatIsNotFinished()
    {
        disk.GoneAfterwards = true;
        Assert.Equal(PrepError.NotFinished, Fails(Format).Error);
    }

    [Fact]
    public void TheListIsOnlyReadHere()
    {
        // Another drive with the same serial is protected. This one was unprotected manually. The window notes its new IDs: with
        // administrator rights nothing is written where anyone can put a link to somewhere else.
        list.Protect(drive with { Ids = ["gpt:TWIN"] });
        list.Unprotect(drive);
        var before = File.ReadAllText(list.File);
        Assert.Equal(["gpt:NEW"], Run(Format).After?.Ids);
        Assert.Equal(before, File.ReadAllText(list.File));
    }

    // Without a format

    [Fact]
    public void WithoutAFormatNothingIsErased()
    {
        var result = Run(new(null, "NEW", true, ["Footage"]));
        Assert.Equal(["rename NEW", "indexing", "folders Footage"], disk.Did);
        Assert.Equal([PrepStage.Checking, PrepStage.Renaming, PrepStage.Indexing, PrepStage.Folders, PrepStage.Verifying], stages);
        Assert.Equal("NEW", result.VolumeName);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void TheNameItAlreadyHasIsLeftAlone()
    {
        Run(Keep with { Name = "OLD" });
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void ARenameFollowsTheRulesOfTheFormatOnTheDrive()
    {
        Run(Keep with { Name = "FIFTEEN_LETTERS" });   // NTFS
        disk.Now = drive with { Volumes = [drive.Volumes[0] with { Filesystem = "exFAT" }] };
        Assert.Equal(PrepError.BadName, Fails(Keep with { Name = "FIFTEEN_LETTERS" }).Error);
    }

    [Theory]
    [InlineData(PrepError.NotMounted)]
    [InlineData(PrepError.NoAccess)]
    [InlineData(PrepError.ReadOnly)]
    public void AVolumeThatCannotBeChangedSaysWhy(PrepError expected)
    {
        var volume = drive.Volumes[0];
        disk.Now = drive with
        {
            Volumes = [expected switch
            {
                PrepError.NotMounted => volume with { Letter = null },
                PrepError.NoAccess => volume with { IsDenied = true, Writable = false },
                _ => volume with { Writable = false },
            }],
        };
        Assert.Equal(expected, Fails(Keep with { Name = "NEW" }).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void IndexingIsLeftAloneOnExFat()
    {
        disk.Now = drive with { Volumes = [drive.Volumes[0] with { Filesystem = "exFAT", IndexingOff = null }] };
        Assert.Empty(Run(Keep with { IndexingOff = true }).Warnings);
        Assert.Empty(disk.Did);
    }

    // Mounting

    Drive Unmounted(params Volume[] more) => drive with { Volumes = [drive.Volumes[0] with { Letter = null }, .. more] };
    void Mount(Drive selected, string? only = null, string letters = "FGH") =>
        new Prepper(disk, list) { Pause = TimeSpan.Zero }.Mount(selected, only is null ? null : new VolumeId(only), [.. letters]);

    [Fact]
    public void MountGivesEachVolumeALetter()
    {
        disk.Now = Unmounted(new Volume(new("w"), "SECOND", null, "NTFS", new(50), null, true));
        Mount(disk.Now);
        Assert.Equal(['F', 'G'], disk.Now.Volumes.Select(v => v.Letter));
    }

    [Fact]
    public void MountOnlyTheOneAskedFor()
    {
        disk.Now = Unmounted(new Volume(new("w"), "SECOND", null, "NTFS", new(50), null, true));
        Mount(disk.Now, "w");
        Assert.Equal([null, 'F'], disk.Now.Volumes.Select(v => v.Letter));
    }

    [Fact]
    public void AMacVolumeNeverGetsALetter()
    {
        disk.Now = drive with { Volumes = [new(new("m"), "", null, "APFS", new(900), null, false) { CanHaveLetter = false }] };
        Assert.Throws<PrepException>(() => Mount(disk.Now));
        Assert.Throws<PrepException>(() => Mount(disk.Now, "m"));
        Assert.DoesNotContain(disk.Did, d => d.StartsWith("letter"));
    }

    [Fact]
    public void AProtectedDriveIsNotMounted()
    {
        list.Protect(drive);
        disk.Now = Unmounted();
        Assert.Equal(PrepError.Protected, Assert.Throws<PrepException>(() => Mount(disk.Now)).Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public void MountWithoutAFreeLetterSaysSo()
    {
        disk.Now = Unmounted();
        Assert.Equal(PrepError.NoFreeLetter, Assert.Throws<PrepException>(() => Mount(disk.Now, letters: "")).Error);
    }
}
