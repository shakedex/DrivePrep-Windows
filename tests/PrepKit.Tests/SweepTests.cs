using System.Runtime.CompilerServices;

namespace PrepKit.Tests;

/// <summary>
/// Only PrepKit.Disk may change a drive, and the window can't reach one at all.
/// Never weaken this test. Move the code instead.
/// </summary>
public class SweepTests
{
    static readonly string[] Destructive =
    [
        "MSFT_", "RemoveData", "CreatePartition", "AddAccessPath", "SetFileSystemLabel", "FSCTL_LOCK_VOLUME",
        "FSCTL_DISMOUNT_VOLUME", "IOCTL_DISK_CREATE_DISK", "IOCTL_DISK_DELETE_DRIVE_LAYOUT", "IOCTL_DISK_SET_",
        "IOCTL_DISK_FORMAT", "DeleteVolumeMountPoint", "SetVolumeMountPoint", "SetVolumeLabel", "diskpart", "format.com",
        "Format-Volume", "Clear-Disk",
    ];

    static readonly string[] Reaching =
        [.. Destructive, "CreateFile", "DeviceIoControl", "PhysicalDrive", "Process.Start", "ProcessStartInfo"];

    internal static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(here, "..", "..", ".."));

    internal static List<string> Files(string folder, params string[] kinds)
    {
        var root = Path.Combine(Repo(), folder);
        if (!Directory.Exists(root)) return [];
        return [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => kinds.Contains(Path.GetExtension(f)))
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))];
    }

    static void AssertNone(IEnumerable<string> files, IEnumerable<string> words)
    {
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            foreach (var word in words)
                Assert.False(source.Contains(word, StringComparison.OrdinalIgnoreCase), $"{Path.GetFileName(file)} contains {word}");
        }
    }

    [Fact]
    public void OnlyPrepKitDiskMayChangeADrive()
    {
        var own = Path.Combine(Repo(), "src", "PrepKit.Disk") + Path.DirectorySeparatorChar;
        var files = Files("src", ".cs", ".xaml", ".txt").Where(f => !f.StartsWith(own, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(files);
        AssertNone(files, Destructive);
    }

    [Theory]
    [InlineData("DrivePrep")]
    [InlineData("DrivePrep.Model")]
    public void TheWindowCannotReachADrive(string project)
    {
        var folder = Path.Combine("src", project);
        Assert.SkipUnless(Directory.Exists(Path.Combine(Repo(), folder)), "Not written yet");
        var files = Files(folder, ".cs", ".xaml", ".txt");
        Assert.NotEmpty(files);
        AssertNone(files, Reaching);
        AssertNone(Files(folder, ".csproj"), ["PrepKit.Disk"]);
    }
}
