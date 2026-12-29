using System.Diagnostics;
using PrepKit;

/// <summary>A virtual disk, plugged in for a check and removed afterwards.</summary>
sealed class VirtualDisk : ITestDisk
{
    /// <summary>An odd size, so it can't be mistaken for a real one.</summary>
    public const int Megabytes = 1536;
    readonly int megabytes;
    readonly string file = Path.Combine(Path.GetTempPath(), $"driveprep-{Guid.NewGuid():N}.vhdx");
    public string Id { get; private set; } = "";
    bool isAttached;

    /// <param name="megabytes">The file only takes up what is written to it.</param>
    public VirtualDisk(int megabytes = Megabytes)
    {
        this.megabytes = megabytes;
        try
        {
            Part($"create vdisk file=\"{file}\" maximum={megabytes} type=expandable");
            Attach();
        }
        catch { Dispose(); throw; }
    }

    public void Attach()
    {
        var before = Ids();
        Part($"select vdisk file=\"{file}\"", "attach vdisk");
        isAttached = true;
        for (var n = 0; n < 40; n++, Thread.Sleep(250))
            if (Ids().Except(before).ToList() is [var added]) { Id = added; return; }
        throw new InvalidOperationException("The virtual disk didn't appear");
    }

    public void Detach() { Part($"select vdisk file=\"{file}\"", "detach vdisk"); isAttached = false; }

    public Drive Read() => DriveReader.Read(Id) ?? throw new InvalidOperationException("The virtual disk can't be read");

    public void Dispose()
    {
        try { if (isAttached) Detach(); } catch (InvalidOperationException) { }   // it may have been ejected
        finally { File.Delete(file); }
    }

    HashSet<string> Ids() => [.. (new DriveReader().Drives().GetAwaiter().GetResult() ?? []).Where(d => d.Size == megabytes * new Bytes(1 << 20)).Select(d => d.Id)];

    static void Part(params string[] lines)
    {
        using var part = Process.Start(new ProcessStartInfo("diskpart") { RedirectStandardInput = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("diskpart didn't start");
        foreach (var line in lines) part.StandardInput.WriteLine(line);
        part.StandardInput.Close();
        var said = part.StandardOutput.ReadToEnd();
        part.WaitForExit();
        if (part.ExitCode != 0) throw new InvalidOperationException(said);
    }
}
