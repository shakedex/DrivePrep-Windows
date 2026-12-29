using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>
/// Asks Windows about a disk, volume or USB hub. The calls and structures are generated from Microsoft's definitions,
/// see NativeMethods.txt. Every question here needs no right to read or write the disk, so asking can't change anything.
/// </summary>
static class Native
{
    /// <summary>Opens a disk or volume only to ask about it, unless more access is asked for.</summary>
    public static SafeFileHandle Open(string path, GENERIC_ACCESS_RIGHTS access = 0)
    {
        var handle = PInvoke.CreateFile(path, (uint)access, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE, null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING, 0, null);
        return handle.IsInvalid ? throw new Win32Exception(Marshal.GetLastPInvokeError()) : handle;
    }

    /// <summary>The answer, or null with Windows' error.</summary>
    public static unsafe byte[]? Ask(SafeFileHandle device, uint code, ReadOnlySpan<byte> question, int room, out WIN32_ERROR error)
    {
        while (true)
        {
            var answer = new byte[room];
            bool worked = PInvoke.DeviceIoControl(device, code, question, answer, out var size, null);
            error = worked ? WIN32_ERROR.NO_ERROR : LastError;
            if (worked) return answer[..(int)size];
            if (error is not (WIN32_ERROR.ERROR_MORE_DATA or WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER) || room > 1 << 20) return null;
            room *= 4;
        }
    }

    /// <summary>Only whether it worked.</summary>
    public static WIN32_ERROR Ask(SafeFileHandle device, uint code)
    {
        Ask(device, code, [], 0, out var error);
        return error;
    }

    /// <summary>An answer of a fixed size. Null when there is none, or a shorter one.</summary>
    public static T? Ask<T>(SafeFileHandle device, uint code) where T : unmanaged =>
        Ask(device, code, [], Math.Max(Unsafe.SizeOf<T>(), 256), out _) is { } answer && MemoryMarshal.TryRead(answer, out T value) ? value : null;

    /// <summary>For questions that are answered in the same structure they are asked in.</summary>
    public static T? Ask<T>(SafeFileHandle device, uint code, T question, int extraRoom = 0) where T : unmanaged
    {
        var asked = new byte[Unsafe.SizeOf<T>() + extraRoom];
        MemoryMarshal.Write(asked, question);
        return Ask(device, code, asked, asked.Length, out _) is { } answer && MemoryMarshal.TryRead(answer, out T value) ? value : null;
    }

    public static WIN32_ERROR LastError => (WIN32_ERROR)Marshal.GetLastPInvokeError();

    /// <summary>Up to the first zero.</summary>
    public static string Text(ReadOnlySpan<char> value) => new(value.IndexOf('\0') is >= 0 and var end ? value[..end] : value);
}
