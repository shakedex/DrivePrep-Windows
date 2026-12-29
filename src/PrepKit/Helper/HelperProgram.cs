using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace PrepKit;

/// <summary>Does what needs Windows' permission.</summary>
public interface IHelper
{
    /// <returns>False when the user declined. Then nothing was started.</returns>
    /// <param name="stayedConnected">Asked right before a drive is changed.</param>
    Task<bool> Run(ImmutableArray<HelperOrder> orders, bool asAdministrator, Func<Drive, bool> stayedConnected, Action<HelperNews> news);
}

/// <summary>
/// Starts the helper for one action and talks to it. Windows asks the user for permission first. Each side makes sure
/// that the other is the program it should be.
/// </summary>
public sealed class HelperProgram(string file, string version) : IHelper
{
    public const string FileName = "DrivePrep.Helper.exe";
    public static HelperProgram Standard(string version) => new(Path.Combine(AppContext.BaseDirectory, FileName), version);

    /// <summary>The window Windows shows its question over.</summary>
    public nint Window { get; set; }
    /// <summary>For the time after the user accepted.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Replaced in automated checks, which can't answer the prompt.</summary>
    internal Func<string, string[], bool, Process?>? Starter { get; init; }

    public async Task<bool> Run(ImmutableArray<HelperOrder> orders, bool asAdministrator, Func<Drive, bool> stayedConnected, Action<HelperNews> news)
    {
        var name = $"DrivePrep-{Guid.NewGuid():N}";
        string[] words = [name, Environment.ProcessId.ToString()];
        Process? process;
        try { process = await Task.Run(() => (Starter ?? Start)(file, words, asAdministrator)); }
        catch (Win32Exception e) when (e.NativeErrorCode == (int)WIN32_ERROR.ERROR_CANCELLED) { return false; }
        catch (Win32Exception e) { throw new PrepException(PrepError.Failed, "The helper didn’t start", $"{e.NativeErrorCode}: {e.Message}"); }
        if (process is null) throw new PrepException(PrepError.Failed, "The helper didn’t start");
        using (process)
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await Connect(pipe, process);
            if (ServerOf(pipe.SafePipeHandle) != process.Id) throw new PrepException(PrepError.Refused, log: "Another program answered instead of the helper");
            await HelperTalk.Run(pipe, new(version, orders), stayedConnected, news);
        }
        return true;
    }

    async Task Connect(NamedPipeClientStream pipe, Process process)
    {
        for (var until = DateTime.UtcNow + Patience; ;)
        {
            try { await pipe.ConnectAsync(500); return; }
            catch (Exception e) when (e is TimeoutException or IOException)
            {
                if (process.HasExited) throw new PrepException(PrepError.Failed, "The helper didn’t start", $"It ended with {process.ExitCode}");
                if (DateTime.UtcNow > until) throw new PrepException(PrepError.Failed, "The helper didn’t start", e.Message);
            }
            catch (UnauthorizedAccessException e) { throw new PrepException(PrepError.Failed, "The helper didn’t start", e.Message); }
        }
    }

    Process? Start(string file, string[] words, bool asAdministrator) => Process.Start(new ProcessStartInfo(file, words)
    {
        UseShellExecute = asAdministrator, Verb = asAdministrator ? "runas" : "", CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
        WorkingDirectory = Path.GetDirectoryName(file) ?? "", ErrorDialog = asAdministrator, ErrorDialogParentHandle = Window,   // so Windows asks over our window
    });

    static int ServerOf(SafePipeHandle pipe) => PInvoke.GetNamedPipeServerProcessId(pipe, out var id) ? (int)id : 0;

    internal static int ClientOf(SafePipeHandle pipe) => PInvoke.GetNamedPipeClientProcessId(pipe, out var id) ? (int)id : 0;
}

/// <summary>A running program, for as long as this is held. Its number can't pass to another one in that time.</summary>
sealed class RunningProgram : IDisposable
{
    readonly SafeFileHandle handle;
    public int Id { get; }
    /// <summary>Its full path.</summary>
    public string File { get; }
    /// <summary>Who runs it, as Windows' security ID.</summary>
    public string User { get; }

    public unsafe RunningProgram(int id)
    {
        Id = id;
        handle = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)id);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var room = new char[32768];
        var size = (uint)room.Length;
        if (!PInvoke.QueryFullProcessImageName(handle, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, room, ref size)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        File = new string(room, 0, (int)size);
        if (!PInvoke.OpenProcessToken(handle, Windows.Win32.Security.TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token))
        {
            var error = Marshal.GetLastPInvokeError();
            User = OwnerOf(id) ?? throw new Win32Exception(error);
            return;
        }
        using (token)
        using (var identity = new System.Security.Principal.WindowsIdentity(token.DangerousGetHandle()))
            User = identity.User?.Value ?? throw new Win32Exception((int)WIN32_ERROR.ERROR_NO_TOKEN);
    }

    /// <summary>
    /// Even an administrator may not open another user's token. The process owner identifies the user as well.
    /// Null when that is a group, which doesn't identify a user.
    /// </summary>
    static unsafe string? OwnerOf(int id)
    {
        using var readable = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_READ_CONTROL, false, (uint)id);
        if (readable.IsInvalid) return null;
        var room = new byte[1024];
        fixed (byte* start = room)
        {
            uint needed;
            if (!PInvoke.GetKernelObjectSecurity(new HANDLE(readable.DangerousGetHandle()), (uint)Windows.Win32.Security.OBJECT_SECURITY_INFORMATION.OWNER_SECURITY_INFORMATION,
                new(start), (uint)room.Length, &needed)) return null;
        }
        // An account of this computer or its domain, or one of Microsoft Entra.
        return new System.Security.AccessControl.RawSecurityDescriptor(room, 0).Owner?.Value is { } owner
            && (owner.StartsWith("S-1-5-21-", StringComparison.Ordinal) || owner.StartsWith("S-1-12-1-", StringComparison.Ordinal)) ? owner : null;
    }

    public void Dispose() => handle.Dispose();
}
