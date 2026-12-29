// Shows what the app sees of the real drives of a test computer. See DEVELOPMENT.md.
using PrepKit;

TestMachine.Require();
AppDomain.CurrentDomain.UnhandledException += (_, e) => { Console.WriteLine($"{(e.ExceptionObject as PrepException)?.Log} {e.ExceptionObject}"); Environment.Exit(4); };
switch (args)
{
    case ["read"]:
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var drives = await new DriveReader().Drives();
        Console.WriteLine(drives is null ? "Can't read the drives" : $"{drives.Count} drives in {watch.ElapsedMilliseconds} ms");
        foreach (var drive in drives ?? [])
        {
            Console.WriteLine($"{drive.Model}, {ByteText.For(drive.Size)}, {drive.Connection}, serial {drive.Link?.Serial ?? "none"}, {drive.State}, fully read: {drive.IsFullyRead}");
            Console.WriteLine($"  {drive.Id}\n  on {drive.DeviceGroup}\n  IDs {string.Join(", ", drive.Ids)}");
            Console.WriteLine($"  empty: {drive.IsEmpty}, no volumes: {drive.HoldsNoVolumes}, unread: {drive.HasUnread}, table: {drive.HasPartitionTable}");
            foreach (var v in drive.Volumes)
                Console.WriteLine($"  {v.Letter?.ToString() ?? "-"} \"{v.Name}\" {v.Filesystem}, used {(v.UsedBytes is { } used ? ByteText.For(used) : "unread")} of {ByteText.For(v.Size)}, indexing off: {v.IndexingOff?.ToString() ?? "-"}, writable: {v.Writable}, leftover: {v.LeftoverBytes?.ToString() ?? "-"}, no files: {v.HoldsNoFiles}");
        }
        return 0;
    // Every disk, also those the app doesn't list, and which ones Windows runs from.
    case ["raw"]:
        Console.WriteLine($"Windows runs from: {(RawReader.WindowsDisks() is { } own ? string.Join(", ", own) : "not known")}");
        foreach (var path in RawReader.DiskPaths())
            Console.WriteLine($"listed: {(RawReader.ReadDevice(path) is { } device ? DriveReader.IsListed(device, RawReader.WindowsDisks()) : null)} {RawReader.ReadDevice(path)}");
        return 0;
    // What this process may really do. Opens the first disk for reading and closes it again.
    case ["rights"]:
        using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
            Console.WriteLine($"Administrators group in use: {new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)}");
        try { using var disk = File.OpenHandle(@"\\.\PhysicalDrive0", FileMode.Open, FileAccess.Read, FileShare.ReadWrite); Console.WriteLine("Raw reading of a disk: allowed"); }
        catch (Exception e) { Console.WriteLine($"Raw reading of a disk: {e.GetType().Name}, {e.Message}"); }
        using (var groups = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("whoami", "/groups /fo csv /nh") { RedirectStandardOutput = true }) ?? throw new InvalidOperationException())
            foreach (var line in groups.StandardOutput.ReadToEnd().Split('\n').Where(l => l.Contains("S-1-16-") || l.Contains("S-1-5-32-544"))) Console.WriteLine(line.Trim());
        return 0;
    // Formats, renames and mounts a virtual disk. Needs administrator rights.
    case ["erase"]:
        return EraseCheck.Run(() => new VirtualDisk());
    // The same on a real drive, which loses everything. Only one whose serial is in this computer's mark.
    case ["drive"]:
        return EraseCheck.Run(() => new RealDrive());
    // One format of it, as it is now.
    case ["format"]:
        return EraseCheck.Once(new RealDrive());
    // Only the parts that need no administrator, at the end of which the drive is ejected and brought back.
    case ["eject"]:
        return EraseCheck.Eject(new RealDrive());
    // How much an empty NTFS drive uses by itself: Probe empty 8, for 8 TB
    case ["empty", var terabytes]:
        return EraseCheck.Empty(int.Parse(terabytes));
    // What works on the real drive without administrator rights, after a format of it.
    case ["ordinary"]:
        return EraseCheck.Ordinary(new RealDrive());
    // Everything the window does by itself, without administrator rights, on the real drive.
    case ["person"]:
        return EraseCheck.Person(new RealDrive());
    case ["as-person", var id, var part]:
        return EraseCheck.AsPerson(id, part == "pulled");
    case ["try-changes", [var letter]]:
        return EraseCheck.TryChanges(letter);
    // The letters that may be given out, as this user sees them.
    case ["letters"]:
        Console.WriteLine(DriveLetters.For((await new DriveReader().Drives() ?? []).First()));
        return 0;
    // The window without rights and the helper with them, on a virtual disk.
    case ["helper"]: return await HelperCheck.Run();
    case ["helper-host", var name, var id]: return await HelperCheck.Host(name, id);
    case ["window", var folder]: return await HelperCheck.Window(folder);
    // Anything after it runs without administrator rights: Probe as-user read
    case ["as-user", .. var rest]:
        return OrdinaryRights.Run(rest);
    default:
        Console.WriteLine("Probe read | raw | rights | erase | drive | format | eject | ordinary | person | empty | letters | helper | as-user ...");
        return 1;
}
