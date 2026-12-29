using System.Globalization;

using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class ActivityTests
{
    static Activity Entry(string drive, string? reason = null) => new(Guid.NewGuid(), DateTimeOffset.Now, drive, null, "Test SSD", new(TB), "SERIAL9", "Eject",
        reason is null ? "Ejected" : "Couldn’t eject", reason is null ? ActivityOutcome.Good : ActivityOutcome.Bad, reason, null, null, null, null);

    static async Task<(DriveList, ActivityLog)> Looked(FakeBackend pc)
    {
        var log = new ActivityLog(null);
        var list = new DriveList(pc, Storage.Demo with { Activity = log }, isDemo: true);
        await list.Look();
        list.SelectAll(true);
        return (list, log);
    }

    static Drive Ssd(params Volume[] volumes) => Drive(serial: "SERIAL9", volumes: volumes.Length == 0 ? [Volume()] : volumes);

    // The file

    [Fact]
    public void JobsAreThereAfterARelaunch()
    {
        using var folder = new TemporaryFolder();
        var file = folder.File("new/activity.jsonl");
        var log = new ActivityLog(file);
        log.Add(Entry("A"));
        log.Add(Entry("B", "Still in use\nby Explorer"));
        Assert.False(log.CannotSave);
        var again = new ActivityLog(file);
        Assert.Equal(["B", "A"], again.Entries.Select(e => e.Drive));
        Assert.Equal(log.Entries, again.Entries);
        Assert.False(again.CannotRead);
    }

    /// <summary>Damaged lines stay where they are, and so does everything around them.</summary>
    [Theory]
    [InlineData("{\"drive\":\"cut o")]   // the PC lost power here
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("\0\0\0\0")]
    public void WhatCannotBeReadIsKept(string damage)
    {
        using var folder = new TemporaryFolder();
        var file = folder.File("activity.jsonl");
        new ActivityLog(file).Add(Entry("A"));
        File.AppendAllText(file, damage);
        var before = File.ReadAllText(file);
        var log = new ActivityLog(file);
        Assert.True(log.CannotRead);
        log.Add(Entry("B"));
        Assert.StartsWith(before + "\n", File.ReadAllText(file));
        Assert.Equal(["B", "A"], new ActivityLog(file).Entries.Select(e => e.Drive));
    }

    [Fact]
    public void AFileThatCannotBeWrittenIsSaid()
    {
        using var folder = new TemporaryFolder();
        Directory.CreateDirectory(folder.File("activity.jsonl"));   // a folder in its place
        var log = new ActivityLog(folder.File("activity.jsonl"));
        log.Add(Entry("A"));
        Assert.True(log.CannotSave);
        Assert.Single(log.Entries);
    }

    // What is noted

    [Fact]
    public void AFailureKeepsItsReasonAndFullError() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd()) { EjectFails = new PrepException(PrepError.InUse) };
        pc.Prepares = async (o, events) => await events.WriteAsync(new(o.Drive.Id,
            End: new Outcome.Failed(new(PrepError.Failed, "Couldn't open device", "Clear: error 5 on SERIAL9"))));
        var (list, log) = await Looked(pc);
        await list.Eject(list.Ejectable);
        await list.Format([(list.Drives[0], "B")]);
        Assert.Equal(["Format, exFAT", "Eject"], log.Entries.Select(e => e.Job));
        var (format, eject) = (log.Entries[0], log.Entries[1]);
        Assert.Equal(("Couldn’t eject", "Still in use"), (eject.Result, eject.Reason));
        Assert.Equal(("Couldn’t erase", "Couldn't open device", ActivityOutcome.Bad), (format.Result, format.Reason, format.Outcome));
        Assert.Contains("Clear: error 5", format.Report);
        Assert.DoesNotContain("SERIAL9", format.Report);
        Assert.Equal("SERIAL9", format.Serial);
    });

    [Fact]
    public void AFormatSaysWhatTheDriveWasCalled() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd(Volume(), Volume("BACKUP", used: null, letter: null, filesystem: "NTFS", size: 1)));
        var (list, log) = await Looked(pc);
        await list.Format([(list.Drives[0], "PROD_01")]);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(("PROD_01", "A, BACKUP", "Ready", null), (entry.Drive, entry.Was, entry.Result, entry.Report));
        Assert.Equal("Test SSD …IAL9, was A, BACKUP", entry.DriveWords);
    });

    [Fact]
    public void AWarningIsTheResult() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd());
        pc.Prepares = async (o, events) => await events.WriteAsync(new(o.Drive.Id,
            End: new Outcome.Done(new("B", ["Indexing is still on", "2 folders are missing"]))));
        var (list, log) = await Looked(pc);
        await list.Format([(list.Drives[0], "B")]);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(("Indexing is still on", "2 folders are missing", ActivityOutcome.Warning), (entry.Result, entry.Reason, entry.Outcome));
        Assert.NotNull(entry.Report);
    });

    [Fact]
    public void AStoppedSpeedTestSaysSo() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd()) { TestNeverEnds = true };
        var (list, log) = await Looked(pc);
        var test = list.TestSpeed(100);
        await pc.TestBegan;
        list.Stop(list.Drives[0]);
        await test;
        var entry = Assert.Single(log.Entries);
        Assert.Equal(("Speed Test, 100 GB", "Stopped", ActivityOutcome.Stopped), (entry.Job, entry.Result, entry.Outcome));
    });

    [Fact]
    public void ASlowdownIsAWarning() => OneThread.Run(async () =>
    {
        using var demo = new SlowingBackend();
        var log = new ActivityLog(null);
        var list = new DriveList(demo.Pc, Storage.Demo with { Activity = log }, isDemo: true);
        await list.Look();
        list.SelectAll(true);
        await list.TestSpeed(100);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(("Slowed to 240 MB/s", ActivityOutcome.Warning), (entry.Result, entry.Outcome));
        Assert.Equal((372, 987, 240), (entry.WriteMBps, entry.ReadMBps, entry.SlowedToMBps));
    });

    sealed class SlowingBackend : IDisposable
    {
        public FakeBackend Pc { get; } = new(Ssd())
        {
            Result = new(372, 987, [.. Enumerable.Repeat(930.0, 46), .. Enumerable.Repeat(240.0, 54)], new(GB)),
        };
        public void Dispose() => Pc.Dispose();
    }

    [Fact]
    public void EveryJobIsNoted() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd(Volume(filesystem: "NTFS") with { LeftoverBytes = new(5) }, Volume("B", used: null, letter: null, size: 1)));
        var (list, log) = await Looked(pc);
        var item = list.Drives[0];
        await list.RemoveLeftover(item);
        await list.Mount([item]);
        await list.Rename(item, "C");
        await list.IndexingOff();
        await list.AddFolders();
        await list.TestSpeed(5);
        list.Protect();
        list.Unprotect(item);
        list.SelectAll(true);
        await list.Eject([item]);
        Assert.Equal(["Remove Test File: Removed", "Mount: Mounted", "Rename: Renamed", "Indexing Off: Indexing off", "Folders: Folders added",
            "Speed Test, 5 GB: Done", "Protect: Protected", "Unprotect: Unprotected", "Eject: Ejected"],
            log.Entries.Reverse().Select(e => $"{e.Job}: {e.Result}"));
        Assert.Equal("A, B", log.Entries.Single(e => e.Job == "Rename").Was);
        Assert.All(log.Entries, e => Assert.Equal(ActivityOutcome.Good, e.Outcome));
    });

    [Fact]
    public void ADeclinedPromptIsNotNoted() => OneThread.Run(async () =>
    {
        using var pc = new FakeBackend(Ssd());
        pc.Prepares = async (o, events) => await events.WriteAsync(new(o.Drive.Id, End: new Outcome.Declined()));
        var (list, log) = await Looked(pc);
        await list.Format([(list.Drives[0], "B")]);
        await list.Rename(list.Drives[0], "B");
        Assert.Empty(log.Entries);
    });

    // Finding and exporting

    [Fact]
    public void SearchFindsNameSerialAndReason()
    {
        var entry = Entry("PROD_01", "Still in use");
        Assert.All(new[] { "", " ", "prod", "serial9", "in use", "EJECT" }, s => Assert.True(entry.Matches(s), s));
        Assert.False(entry.Matches("SHUTTLE"));
    }

    [Fact]
    public void TheSpreadsheetSurvivesCommasQuotesLinesAndRegions()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var entry = Entry("A, \"B\" כונן", "One\nTwo") with { WriteMBps = 1371.6, Date = new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero).ToLocalTime() };
            var lines = ActivityCsv.Text([entry]).Split("\r\n");
            Assert.StartsWith("\uFEFFDate,Drive,Was,Model,Size (GB),Serial,Job,Result,Reason,Write MB/s,Read MB/s,Slowed to MB/s", lines[0]);
            Assert.Matches(@"^2026-03-0\d \d\d:06:07,", lines[1]);
            Assert.Contains(",\"A, \"\"B\"\" כונן\",,Test SSD,1000,SERIAL9,Eject,Couldn’t eject,\"One\nTwo\",1372,,", lines[1]);
            Assert.Equal(3, lines.Length);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>A drive's name is anyone's text. A spreadsheet must not run it.</summary>
    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    public void ANameIsNeverAFormula(string name) => Assert.Contains($",'{name},", ActivityCsv.Text([Entry(name)]));
}
