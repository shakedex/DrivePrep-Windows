using System.Collections.Immutable;

namespace PrepKit;

public enum DiskFormat { ExFat, Ntfs }

public static class DiskFormats
{
    public static string Label(this DiskFormat format) => format == DiskFormat.ExFat ? "exFAT" : "NTFS";
}

/// <summary>What to do to a drive. Without a format it is kept as it is, and nothing is erased.</summary>
public sealed record PrepOptions(DiskFormat? Format, string? Name, bool IndexingOff, ImmutableArray<string> Folders);

public enum PrepStage { Checking, Erasing, Renaming, Indexing, Folders, Verifying, WaitingForSpeedTest, Writing, Reading }

/// <summary><paramref name="Fraction"/> is from 0 to 1, only while writing and reading.</summary>
public readonly record struct PrepStep(PrepStage Stage, double Fraction = 0);

/// <param name="After">The drive as it was read at the end. Only after a format.</param>
public sealed record PrepResult(string VolumeName, ImmutableArray<string> Warnings, Drive? After = null);

/// <param name="WriteSamples">Write speed across the test, one reading per equal slice of the file, in MB/s.</param>
/// <param name="SampleBytes">How much of the file each reading covers.</param>
public sealed record SpeedResult(double WriteMBps, double ReadMBps, ImmutableArray<double> WriteSamples, Bytes SampleBytes)
{
    /// <summary>
    /// Where the drive stopped keeping its opening pace, if it did: many portable SSDs write fast until their cache
    /// fills and then drop to a fraction of that.
    /// </summary>
    public (Bytes AfterBytes, double ToMBps)? Slowdown
    {
        get
        {
            var n = WriteSamples.Length;
            if (n < 10) return null;
            var opening = WriteSamples.Take(Math.Max(n / 5, 2)).Order().ToArray();
            var pace = opening[opening.Length / 2];
            if (pace <= 0) return null;
            for (var index = n / 5; index < n - 1; index++)
            {
                var average = WriteSamples.Skip(index).Average();
                if (WriteSamples[index] < pace * 0.7 && average < pace * 0.7) return (index * SampleBytes, average);
            }
            return null;
        }
    }
}
