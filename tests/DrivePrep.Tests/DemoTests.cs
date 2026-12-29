namespace DrivePrep.Tests;

public class DemoTests
{
    [Fact]
    public void TheDemoShowsEveryCase() => OneThread.Run(async () =>
    {
        using var demo = new DemoBackend();
        var list = new DriveList(demo, Storage.Demo, isDemo: true);
        await list.Look();
        Assert.Equal(
        [
            "Untitled (E:), SanDisk Extreme 55AE, Empty, 2 TB, USB 3.2, 10 Gb/s",
            "PROD_A (F:), Samsung PSSD T7 Shield …417P, 812 GB of 4 TB, USB 2, 480 Mb/s",
            "MASTER_B (G:), LaCie Rugged SSD Pro, 20 GB of 1 TB, Thunderbolt, 20 GB test file",
            "No name, Crucial X9 Pro, No volumes, 2 TB, USB 3.2, 10 Gb/s",
            "SHUTTLE (H:), G-DRIVE SSD, 640 GB of 2 TB, USB 3, 5 Gb/s",
            "No name (I:), Samsung Portable SSD T9, Unread, 4 TB, USB 3.2, 20 Gb/s, BitLocker locked",
            "MY_FILES (J:), Samsung PSSD T7 Shield …093K, 2.7 TB of 4 TB, USB 3.2, 10 Gb/s, Protected",
            "No name, WD My Passport, Unread, 2 TB, USB 3, 5 Gb/s",
        ], list.Drives.Select(d => d.Spoken));
        Assert.Equal(["None"], list.Drives.Where(d => d.Drive.Volumes.IsEmpty).Select(d => d.FormatWords));
        Assert.Equal("APFS", list.Drives[7].FormatWords);
        Assert.False(list.Drives[7].CanMount);
    });

    [Fact]
    public void TheDemoSavesNothing()
    {
        static string[] Saved() => [.. new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "DrivePrep")).Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
            .Select(f => $"{f} {File.GetLastWriteTimeUtc(f):O}").Order()];
        var before = Saved();
        string file;
        using (var demo = new DemoBackend())
        {
            file = demo.Protected.File;
            OneThread.Run(async () =>
            {
                var list = new DriveList(demo, Storage.Demo, isDemo: true);
                await list.Look();
                list.SelectOnly([list.Drives[0]]);
                list.Protect();
                Assert.True(list.Drives[0].IsProtected);
                list.Recipe = new(DiskFormat.Ntfs, false, true);
                list.Folders.Clear();
                list.SaveFolders();
            });
        }
        Assert.Equal(before, Saved());
        Assert.False(File.Exists(file));   // its own list goes with it
    }
}
