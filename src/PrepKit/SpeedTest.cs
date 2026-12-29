using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>
/// Writes one large file and reads it back, without Windows' cache: the same kind of load as offloading camera files.
/// Windows removes the file when the test ends, also when the app crashes.
/// </summary>
public static class SpeedTest
{
    /// <summary>The same as on the Mac, so each app finds what the other left behind.</summary>
    public const string FileName = ".driveprep-speedtest";
    const int Block = 8 << 20;

    /// <param name="root">Ends in a backslash.</param>
    public static SpeedResult Run(string root, Bytes size, Action<PrepStep> progress, CancellationToken stop)
    {
        var bytes = size.Value - size.Value % Block;
        if (RawReader.Space(root) is not { Available: var available }) throw Failure("Couldn’t read the free space");
        if (bytes <= 0 || available - new Bytes(64 << 20) < new Bytes(bytes)) throw new PrepException(PrepError.NotEnoughSpace);

        using var buffer = new Aligned(Block);
        RandomNumberGenerator.Fill(buffer.Span);   // so the drive can't make it smaller

        // Whole percents only, so a fast drive doesn't flood the window.
        var last = (Stage: PrepStage.Checking, Percent: -1);
        void Report(PrepStage stage, long done)
        {
            var now = (stage, (int)(done * 100 / bytes));
            if (now == last) return;
            last = now;
            progress(new(stage, now.Item2 / 100.0));
        }

        const uint access = (uint)(GENERIC_ACCESS_RIGHTS.GENERIC_READ | GENERIC_ACCESS_RIGHTS.GENERIC_WRITE) | (uint)FILE_ACCESS_RIGHTS.DELETE;
        using var file = PInvoke.CreateFile(root + FileName, access, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_DELETE, null, FILE_CREATION_DISPOSITION.CREATE_ALWAYS,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_HIDDEN | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_DELETE_ON_CLOSE | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_NO_BUFFERING
            | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT, null);
        if (file.IsInvalid) throw Failure("Couldn’t write to the drive");

        // One reading for each hundredth of the file, to show where a drive slows down.
        var slice = Math.Max((bytes / 100 + Block - 1) / Block * Block, Block);
        var samples = ImmutableArray.CreateBuilder<double>();
        double Pace(long count, long since) => count / 1e6 / Math.Max(Stopwatch.GetElapsedTime(since).TotalSeconds, 1e-6);

        var start = Stopwatch.GetTimestamp();
        var (sliceStart, sliceBytes) = (start, 0L);
        for (long done = 0; done < bytes;)
        {
            stop.ThrowIfCancellationRequested();
            Move(() => RandomAccess.Write(file, buffer.Span, done), "Couldn’t write to the drive");
            done += Block;
            sliceBytes += Block;
            if (sliceBytes >= slice || done == bytes)
            {
                samples.Add(Pace(sliceBytes, sliceStart));
                (sliceStart, sliceBytes) = (Stopwatch.GetTimestamp(), 0);
            }
            Report(PrepStage.Writing, done);
        }
        // Counts until it is really on the drive.
        Move(() => RandomAccess.FlushToDisk(file), "Couldn’t write to the drive");
        var write = Pace(bytes, start);

        start = Stopwatch.GetTimestamp();
        for (long done = 0; done < bytes; done += Block)
        {
            stop.ThrowIfCancellationRequested();
            var read = 0;
            Move(() => read = RandomAccess.Read(file, buffer.Span, done), "Couldn’t read from the drive");
            if (read != Block) throw new PrepException(PrepError.Failed, "Couldn’t read from the drive");
            Report(PrepStage.Reading, done + Block);
        }
        return new SpeedResult(write, Pace(bytes, start), samples.ToImmutable(), new(slice));
    }

    /// <summary>The size of a test file that was left behind, or null. Only a plain file with exactly our name counts.</summary>
    internal static Bytes? Leftover(string root)
    {
        try
        {
            var file = new FileInfo(root + FileName);
            return file.Exists && (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0 ? new(file.Length) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Deletes only that file.</summary>
    internal static void RemoveLeftover(string root)
    {
        if (Leftover(root) is null) return;
        try { File.Delete(root + FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, "Couldn’t remove the test file", e.Message); }
    }

    static void Move(Action transfer, string what)
    {
        try { transfer(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, what, e.Message); }
    }

    static PrepException Failure(string what)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        return (WIN32_ERROR)error.NativeErrorCode switch
        {
            WIN32_ERROR.ERROR_ACCESS_DENIED => new PrepException(PrepError.NoAccess, log: $"{what}: {error.Message}"),
            WIN32_ERROR.ERROR_WRITE_PROTECT => new PrepException(PrepError.ReadOnly, log: $"{what}: {error.Message}"),
            _ => new PrepException(PrepError.Failed, what, error.Message),
        };
    }

    /// <summary>Reading and writing without the cache needs memory that starts at a round address.</summary>
    sealed unsafe class Aligned(int size) : IDisposable
    {
        void* memory = NativeMemory.AlignedAlloc((nuint)size, 65536);
        public Span<byte> Span => new(memory, size);
        public void Dispose() { NativeMemory.AlignedFree(memory); memory = null; }
    }
}
