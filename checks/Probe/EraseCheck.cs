using System.Collections.Immutable;
using System.Diagnostics;
using PrepKit;

/// <summary>The whole way from order to ready, done by Windows on one disk. Touches no other.</summary>
static class EraseCheck
{
    static int wrong;
    static void Is(string what, object? expected, object? actual)
    {
        var good = Equals(expected, actual);
        if (!good) wrong++;
        Console.WriteLine($"  {(good ? "ok   " : "WRONG")} {what}: {actual ?? "nothing"}{(good ? "" : $", expected {expected ?? "nothing"}")}");
    }

    static PrepException? Try(Action action)
    {
        try { action(); return null; } catch (PrepException e) { return e; }
    }

    public static int Run(Func<ITestDisk> make)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        var list = new ProtectedDrives(Path.Combine(folder.FullName, "protected.json"));
        var prepper = new Prepper(new WindowsDisks(), list);
        PrepResult? result = null;
        PrepException? Prepare(Drive drive, PrepOptions options, Action<PrepStep>? step = null)
        {
            var watch = Stopwatch.StartNew();
            result = null;
            var error = Try(() => result = prepper.Prepare(drive, options, [.. DriveLetters.For(drive)], step ?? (_ => { })));
            Console.WriteLine($"{(options.Format is { } f ? $"Format to {f.Label()}" : "Keep")} \"{options.Name}\": {(error is null ? "done" : $"{error.Error}, {error.Message}, {error.Log}")} in {watch.ElapsedMilliseconds} ms");
            return error;
        }
        try
        {
            using var disk = make();
            if (disk is VirtualDisk)
            {
                var blank = disk.Read();
                Console.WriteLine($"New virtual disk {blank.Model}, {ByteText.For(blank.Size)}");
                Is("called blank or empty", false, blank.IsEmpty);
                Is("has a partition table", false, blank.HasPartitionTable);
            }

            foreach (var (format, name, indexingOff) in new[] { (DiskFormat.ExFat, "PROD_01", false), (DiskFormat.Ntfs, "PROD_NTFS_01", true), (DiskFormat.ExFat, "PROD_02", false) })
            {
                var before = disk.Read();
                Is("error", null, Prepare(before, new(format, name, indexingOff, ["Footage", @"Footage\A_Cam", "Audio"]))?.Error);
                Is("warnings", "", result is null ? null : string.Join("; ", result.Warnings));
                var now = disk.Read();
                Is("volumes", 1, now.Volumes.Length);
                var volume = MainOf(now);
                Is("name", name, volume.Name);
                Is("format", format.Label(), volume.Filesystem);
                Is("letter kept", before.MainVolume?.Letter ?? DriveLetters.For(before)[0], volume.Letter);
                Is("indexing off", format == DiskFormat.Ntfs ? true : null, volume.IndexingOff);
                Is("folders seen by its letter", true, Directory.Exists($@"{volume.Letter}:\Footage\A_Cam") && Directory.Exists($@"{volume.Letter}:\Audio"));
                Is("empty", true, now.IsEmpty);
                Console.WriteLine($"        used by itself: {volume.UsedBytes}, on {now.Connection}");
                Is("new IDs", false, now.Ids.Overlaps(before.Ids));
            }

            var drive = disk.Read();
            var letter = MainOf(drive).Letter ?? throw new InvalidOperationException("It has no letter");
            File.WriteAllText($@"{letter}:\Footage\A001.mov", "footage");
            bool IsUntouched() => File.Exists($@"{letter}:\Footage\A001.mov") && MainOf(disk.Read()).Name == "PROD_02";

            using (File.OpenRead($@"{letter}:\Footage\A001.mov"))
                Is("a format while a file is open", PrepError.InUse, Prepare(drive, new(DiskFormat.ExFat, "LOST", false, []))?.Error);
            Is("untouched", true, IsUntouched());

            list.Protect(drive);
            Is("a format of a protected drive", PrepError.Protected, Prepare(drive, new(DiskFormat.ExFat, "LOST", false, []))?.Error);
            Is("a rename of a protected drive", PrepError.Protected, Prepare(drive, new(null, "LOST", false, []))?.Error);
            Is("untouched", true, IsUntouched());
            list.Unprotect(drive);

            Is("a format of a drive that was swapped", PrepError.DriveChanged, Prepare(drive with { Ids = ["gpt:OTHER"] }, new(DiskFormat.ExFat, "LOST", false, []))?.Error);
            Is("untouched", true, IsUntouched());

            var replugged = false;
            Is("a format of a drive replugged meanwhile", true, Prepare(drive, new(DiskFormat.ExFat, "LOST", false, []), step =>
            {
                if (step.Stage != PrepStage.Erasing || replugged) return;
                replugged = true;
                disk.Detach();
                disk.Attach();
            })?.Error is PrepError.DriveChanged or PrepError.InUse);
            Is("untouched", true, IsUntouched());

            drive = disk.Read();
            Is("a rename", null, Prepare(drive, new(null, "RENAMED", false, ["Extra"]))?.Error);
            Is("name", "RENAMED", MainOf(disk.Read()).Name);
            Is("file still there", true, File.Exists($@"{letter}:\Footage\A001.mov"));

            RemoveLetter(letter);
            drive = disk.Read();
            Is("mounted without a letter", false, drive.IsMounted);
            Is("mount", null, Try(() => prepper.Mount(drive, null, [.. DriveLetters.For(drive)]))?.Error);
            Is("mounted", true, disk.Read().IsMounted);
            if (disk is RealDrive real) { TestSpeed(real, list); EjectAndBack(real, list); }
        }
        finally { folder.Delete(true); }
        Console.WriteLine(wrong == 0 ? "All as expected" : $"{wrong} WRONG");
        return wrong == 0 ? 0 : 2;
    }

    public static int Once(ITestDisk disk)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try
        {
            var prepper = new Prepper(new WindowsDisks(), new ProtectedDrives(Path.Combine(folder.FullName, "protected.json")));
            var watch = Stopwatch.StartNew();
            var error = Try(() => prepper.Prepare(disk.Read(), new(DiskFormat.ExFat, "PROD_01", false, []), [.. "PQRSTUVW"], _ => { }));
            Is("a format", null, error is null ? null : $"{error.Error}, {error.Message}, {error.Log}");
            Console.WriteLine($"        in {watch.ElapsedMilliseconds} ms");
        }
        finally { folder.Delete(true); }
        return wrong == 0 ? 0 : 2;
    }

    /// <summary>What a freshly formatted NTFS drive of this size uses by itself, and whether the app calls it empty.</summary>
    public static int Empty(int terabytes)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try
        {
            using var disk = new VirtualDisk(terabytes * 1_000_000 + 7);
            var prepper = new Prepper(new WindowsDisks(), new ProtectedDrives(Path.Combine(folder.FullName, "protected.json")));
            Is("a format", null, Try(() => prepper.Prepare(disk.Read(), new(DiskFormat.Ntfs, "BIG", true, ["Footage"]), [.. "PQRSTUVW"], _ => { })) is { } e ? $"{e.Error}, {e.Log}" : null);
            var watch = Stopwatch.StartNew();
            var drive = disk.Read();
            Console.WriteLine($"{terabytes} TB: uses {MainOf(drive).UsedBytes} bytes by itself, read in {watch.ElapsedMilliseconds} ms");
            Is("empty", true, drive.IsEmpty);
            File.WriteAllText($@"{MainOf(drive).Letter}:\Footage\A001.mov", "footage");
            Is("empty with one small file on it", false, MainOf(disk.Read()).HoldsNoFiles);
        }
        finally { folder.Delete(true); }
        return wrong == 0 ? 0 : 2;
    }

    /// <summary>Formats it as each format and lets a program without administrator rights try the rest.</summary>
    public static int Ordinary(RealDrive disk)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try
        {
            var prepper = new Prepper(new WindowsDisks(), new ProtectedDrives(Path.Combine(folder.FullName, "protected.json")));
            foreach (var format in new[] { DiskFormat.ExFat, DiskFormat.Ntfs })
            {
                Is($"a format to {format.Label()}", null, Try(() => prepper.Prepare(disk.Read(), new(format, "TEST", false, []), [.. "PQRSTUVW"], _ => { })) is { } e ? $"{e.Error}, {e.Log}" : null);
                var volume = MainOf(disk.Read());
                Console.WriteLine($"        Windows leaves indexing off: {volume.IndexingOff?.ToString() ?? "it has none"}");
                OrdinaryRights.Run(["try-changes", $"{volume.Letter}"]);
            }
        }
        finally { folder.Delete(true); }
        return wrong == 0 ? 0 : 2;
    }

    public static int TryChanges(char letter)
    {
        static string Attempt(Action action) { try { action(); return "allowed"; } catch (Exception e) { return $"{e.GetType().Name}, {e.Message}"; } }
        Console.WriteLine($"        rename without rights: {Attempt(() => new DriveInfo($"{letter}").VolumeLabel = "ORDINARY")}");
        Console.WriteLine($"        indexing off without rights: {Attempt(() => { var root = new DirectoryInfo($@"{letter}:\"); root.Attributes |= FileAttributes.NotContentIndexed; })}");
        Console.WriteLine($"        a folder without rights: {Attempt(() => Directory.CreateDirectory($@"{letter}:\Ordinary"))}");
        return 0;
    }

    public static int Eject(RealDrive disk)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try { EjectAndBack(disk, new ProtectedDrives(Path.Combine(folder.FullName, "protected.json"))); }
        finally { folder.Delete(true); }
        Console.WriteLine(wrong == 0 ? "All as expected" : $"{wrong} WRONG");
        return wrong == 0 ? 0 : 2;
    }

    static Drive Look(DriveSource source, RealDrive disk) =>
        (source.Drives().GetAwaiter().GetResult() ?? []).Single(d => d.Id.Equals(disk.Id, StringComparison.OrdinalIgnoreCase));

    static void TestSpeed(RealDrive disk, ProtectedDrives list)
    {
        using var source = new DriveSource();
        Drive Look() => EraseCheck.Look(source, disk);
        var work = new DriveWork(source, list);
        var speed = work.TestSpeed(Look(), 200 * Bytes.MB, _ => { }, CancellationToken.None);
        Console.WriteLine($"Speed test, 200 MB: write {speed.WriteMBps:0.0}, read {speed.ReadMBps:0.0} MB/s");
        Is("nothing left behind", null, MainOf(Look()).LeftoverBytes);
    }

    static void EjectAndBack(RealDrive disk, ProtectedDrives list)
    {
        using var source = new DriveSource();
        Drive Look() => EraseCheck.Look(source, disk);
        var work = new DriveWork(source, list);
        Console.WriteLine($"A card in a reader: {source.IsCard(Look())}");
        using (File.Create($@"{MainOf(Look()).Letter}:\open.mov"))
            Is("an eject while a file is open", PrepError.InUse, Try(() => work.Eject([Look()]))?.Error);
        Is("still there", true, disk.IsThere);
        var before = Look();
        var ejected = Try(() => work.Eject([before]));
        Is("an eject", null, ejected is null ? null : $"{ejected.Error}, {ejected.Message}, {ejected.Log}");
        Thread.Sleep(1000);
        Is("gone", false, disk.IsThere);
        Is("noticed", false, source.StayedConnected(before));
        disk.Detach();
        disk.Attach();
        Is("back after switching its port", true, disk.IsThere);
    }

    /// <summary>What the window does by itself, by a program without administrator rights, on the real drive. This side only pulls the plug.</summary>
    public static int Person(RealDrive disk)
    {
        var first = OrdinaryRights.Run(["as-person", disk.Id, "rest"]);
        Is("gone after the eject", false, disk.IsThere);
        disk.Detach();
        disk.Attach();
        Is("back after switching its port", true, disk.IsThere);
        // Last, because not every computer brings a drive back whose port was switched off while it was writing.
        var pulled = Task.Run(async () => { await Task.Delay(8000); disk.Detach(); });
        var second = OrdinaryRights.Run(["as-person", disk.Id, "pulled"]);
        pulled.GetAwaiter().GetResult();
        return first + second + wrong == 0 ? 0 : 2;
    }

    public static int AsPerson(string id, bool isPulled)
    {
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try
        {
            using var source = new DriveSource();
            Drive Look() => (source.Drives().GetAwaiter().GetResult() ?? []).Single(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            var list = new ProtectedDrives(Path.Combine(folder.FullName, "protected.json"));
            var work = new DriveWork(source, list);
            var drive = Look();
            if (isPulled)
            {
                var watch = Stopwatch.StartNew();
                var error = Try(() => work.TestSpeed(drive, 2000 * Bytes.MB, _ => { }, CancellationToken.None));
                Console.WriteLine($"Pulled during a speed test: {error?.Error}, {error?.Message}, {error?.Log}, after {watch.ElapsedMilliseconds} ms");
                Is("it ends with an error", true, error is not null);
                Thread.Sleep(2000);   // Windows tells a moment later
                Is("noticed", false, source.StayedConnected(drive));
                return wrong == 0 ? 0 : 2;
            }
            var root = $@"{MainOf(drive).Letter}:\";
            Is("nothing left behind by the pulled test", null, MainOf(drive).LeftoverBytes);
            Is("folders", null, Try(() => work.AddFolders(drive, ["Audio", @"Footage\A_Cam"], _ => { }))?.Error);
            Is("folders are there", true, Directory.Exists(root + @"Footage\A_Cam"));
            File.WriteAllText(root + "driveprep-speedtest", "mine");
            File.WriteAllText(root + SpeedTest.FileName, "left behind");
            Is("a leftover file is seen", new Bytes(11), MainOf(Look()).LeftoverBytes);
            Is("removing it", null, Try(() => work.RemoveLeftover(Look()))?.Error);
            Is("it is gone, and the one with nearly its name isn't", (false, true), (File.Exists(root + SpeedTest.FileName), File.Exists(root + "driveprep-speedtest")));
            drive = Look();
            list.Protect(drive);
            Is("folders on a protected drive", PrepError.Protected, Try(() => work.AddFolders(drive, ["No"], _ => { }))?.Error);
            Is("a speed test of a protected drive", PrepError.Protected, Try(() => work.TestSpeed(drive, 100 * Bytes.MB, _ => { }, CancellationToken.None))?.Error);
            Is("an eject of a protected drive", PrepError.Protected, Try(() => work.Eject([drive]))?.Error);
            list.Unprotect(drive);
            using (var stop = new CancellationTokenSource(3000))
            {
                try { work.TestSpeed(drive, 1000 * Bytes.MB, _ => { }, stop.Token); Is("stopped", true, false); }
                catch (OperationCanceledException) { Is("stopped", true, true); }
            }
            Is("nothing left behind", null, MainOf(Look()).LeftoverBytes);
            using (File.Create(root + "open.mov"))
            {
                var error = Try(() => work.Eject([Look()]));
                Is("an eject while a file is open", PrepError.InUse, error?.Error);
                Console.WriteLine($"        {error?.Message}, {error?.Log}");
            }
            var ejected = Try(() => work.Eject([Look()]));
            Is("an eject", null, ejected is null ? null : $"{ejected.Error}, {ejected.Log}");
            return wrong == 0 ? 0 : 2;
        }
        finally { folder.Delete(true); }
    }

    static Volume MainOf(Drive drive) => drive.MainVolume ?? throw new InvalidOperationException("It has no volume");

    static void RemoveLetter(char letter)
    {
        using var remove = Process.Start("mountvol", $"{letter}: /d");
        remove.WaitForExit();
    }
}
