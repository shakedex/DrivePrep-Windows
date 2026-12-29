using System.Collections.Immutable;
using System.Diagnostics;
using PrepKit;

/// <summary>
/// The window and the helper as two programs: one without administrator rights, one with. On a virtual disk.
/// The prompt can't be answered here, so the elevated part starts the helper on request.
/// </summary>
static class HelperCheck
{
    static string Asking(string folder, int n) => Path.Combine(folder, $"ask-{n}.txt");
    static string Started(string folder, int n) => Path.Combine(folder, $"started-{n}.txt");
    static void Put(string file, string words) { File.WriteAllText(file + ".new", words); File.Move(file + ".new", file); }

    static async Task<string> Wait(string file)
    {
        for (var until = DateTime.UtcNow.AddSeconds(60); DateTime.UtcNow < until; await Task.Delay(50))
            if (File.Exists(file)) return File.ReadAllText(file);
        throw new TimeoutException(file);
    }

    /// <summary>With rights: makes the disk, and starts the helper when asked.</summary>
    public static async Task<int> Run()
    {
        using var disk = new VirtualDisk();
        var folder = Directory.CreateTempSubdirectory("driveprep-check-");
        try
        {
            var window = Task.Run(() => OrdinaryRights.Run(["window", folder.FullName]));
            for (var n = 0; !window.IsCompleted; n++)
            {
                var asked = Wait(Asking(folder.FullName, n));
                await Task.WhenAny(asked, window);
                if (!asked.IsCompletedSuccessfully) break;
                var words = asked.Result.Split('|');
                if (words[0] == "replug") { disk.Detach(); disk.Attach(); await Task.Delay(1000); }
                using var helper = Process.Start(new ProcessStartInfo(Environment.ProcessPath ?? "dotnet", [typeof(HelperCheck).Assembly.Location, "helper-host", words[1], words[2]]) { UseShellExecute = false });
                Put(Started(folder.FullName, n), $"{helper?.Id}");
            }
            var code = await window;
            Eject(folder.FullName);
            return code;
        }
        finally { folder.Delete(true); }
    }

    /// <summary>Windows allows ejecting without elevation only in an interactive session, so this part is elevated.</summary>
    static void Eject(string folder)
    {
        using var source = new DriveSource();
        var drive = Look(source).GetAwaiter().GetResult();
        var work = new DriveWork(source, new ProtectedDrives(Path.Combine(folder, "protected.json")));
        string Try() { try { work.Eject([drive]); return $"gone, still listed: {Look(source).ContinueWith(t => t.IsCompletedSuccessfully).GetAwaiter().GetResult()}"; } catch (PrepException e) { return $"{e.Message}, {e.Log}"; } }
        using (File.Create($@"{drive.MainVolume?.Letter}:\open.mov")) Console.WriteLine($"Eject with a file open: {Try()}");
        Console.WriteLine($"Eject: {Try()}");
    }

    static async Task<Drive> Look(DriveSource source) =>
        (await source.Drives() ?? []).Single(d => d.Size == VirtualDisk.Megabytes * new Bytes(1 << 20));   // plugged in again it has another ID

    /// <summary>The helper itself, for a window that is this same tool.</summary>
    public static Task<int> Host(string name, string id) => HelperHost.Run([name, id], file => file.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), "0.0.0");

    /// <summary>Without rights: what the app's window does.</summary>
    public static async Task<int> Window(string folder)
    {
        using var source = new DriveSource();
        var events = 0;
        source.Changed += () => events++;
        var (count, what) = (0, "start");
        var helper = new HelperProgram("", "0.0.0")
        {
            Starter = (_, words, _) =>
            {
                var n = count++;
                Put(Asking(folder, n), $"{what}|{words[0]}|{words[1]}");
                return Process.GetProcessById(int.Parse(Wait(Started(folder, n)).GetAwaiter().GetResult()));
            },
        };
        async Task Ask(string title, Drive drive, HelperOrder order)
        {
            Console.WriteLine(title);
            var watch = Stopwatch.StartNew();
            await helper.Run([order], true, source.StayedConnected, n => Console.WriteLine($"  {watch.ElapsedMilliseconds,5} ms {(n.IsEnd ? n.Done is { } done ? $"done {done.VolumeName} {string.Join(", ", done.Warnings)}" : $"{n.Failed}" : n.Step?.Stage)}"));
        }

        var drive = await Look(source);
        var erase = new PrepOptions(DiskFormat.ExFat, "PROD_01", false, ["Footage"]);
        await Ask("Format", drive, new HelperOrder.Prepare(drive, erase, DriveLetters.For(drive)));
        drive = await Look(source);
        Console.WriteLine($"Now: session {drive.Session}, {events} notices, {drive.Volumes.Single()}");

        what = "replug";
        await Ask("Format, with the drive out and in while Windows asks", drive, new HelperOrder.Prepare(drive, erase with { Name = "LOST" }, DriveLetters.For(drive)));
        what = "start";
        var before = drive;
        drive = await Look(source);
        Console.WriteLine($"Now: session {drive.Session}, stayed connected: {source.StayedConnected(before)}, {events} notices, name {drive.MainVolume?.Name}");

        await Ask("Rename", drive, new HelperOrder.Prepare(drive, new(null, "PROD_02", false, []), ""));
        drive = await Look(source);
        var work = new DriveWork(source, new ProtectedDrives(Path.Combine(folder, "protected.json")));
        Console.WriteLine($"Folders without rights: {string.Join(", ", work.AddFolders(drive, ["Audio", @"Footage\A"], _ => { }).Warnings)} {string.Join(", ", Directory.EnumerateDirectories($@"{drive.MainVolume?.Letter}:\"))}");
        var speed = work.TestSpeed(drive, 200 * Bytes.MB, _ => { }, CancellationToken.None);
        Console.WriteLine($"Speed test without rights: write {speed.WriteMBps:0}, read {speed.ReadMBps:0} MB/s, left behind: {(await Look(source)).MainVolume?.LeftoverBytes?.ToString() ?? "nothing"}");
        return 0;
    }
}
