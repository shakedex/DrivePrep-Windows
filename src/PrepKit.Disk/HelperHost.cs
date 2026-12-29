using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Pipes;

namespace PrepKit;

/// <summary>Lets exactly one program in: the window that started this helper.</summary>
public static partial class HelperHost
{
    /// <param name="args">The name of the pipe to open, and the number of the window's process.</param>
    /// <param name="isWindow">Whether a program, by its full path, is our window.</param>
    /// <returns>0 when it was served, anything else when it was turned away.</returns>
    public static async Task<int> Run(string[] args, Func<string, bool> isWindow, string version)
    {
        if (args is not [var name, var number] || !PipeName().IsMatch(name) || !int.TryParse(number, out var id)) return 2;
        // The permission prompt may have been answered with another account's password. The window then belongs to a different user.
        OthersPrograms.Allow(true);
        using var window = new RunningProgram(id);
        OthersPrograms.Allow(false);
        if (!isWindow(window.File)) return 3;

        await using var pipe = Open(name, window.User);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await pipe.WaitForConnectionAsync(patience.Token); }
        catch (OperationCanceledException) { return 4; }
        if (HelperProgram.ClientOf(pipe.SafePipeHandle) != window.Id) return 5;

        await new HelperServer(new WindowsDisks(), ProtectedDrives.Standard(), version).Serve(pipe);
        return 0;
    }

    /// <summary>Uses a unique name and accepts one local connection from that user.</summary>
    static unsafe NamedPipeServerStream Open(string name, string user)
    {
        var access = new PipeSecurity();
        access.AddAccessRule(new(new SecurityIdentifier(user), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        using (var me = WindowsIdentity.GetCurrent())
            if (me.User is { } own) access.AddAccessRule(new(own, PipeAccessRights.FullControl, AccessControlType.Allow));
        const int room = 1 << 16;
        SafeFileHandle handle;
        fixed (byte* who = access.GetSecurityDescriptorBinaryForm())
        {
            var security = new SECURITY_ATTRIBUTES { nLength = (uint)sizeof(SECURITY_ATTRIBUTES), lpSecurityDescriptor = who };
            handle = PInvoke.CreateNamedPipe($@"\\.\pipe\{name}",
                FILE_FLAGS_AND_ATTRIBUTES.PIPE_ACCESS_DUPLEX | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_FIRST_PIPE_INSTANCE,
                NAMED_PIPE_MODE.PIPE_TYPE_BYTE | NAMED_PIPE_MODE.PIPE_REJECT_REMOTE_CLIENTS, 1, room, room, 0, security);
        }
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        var pipe = new SafePipeHandle(handle.DangerousGetHandle(), ownsHandle: true);
        handle.SetHandleAsInvalid();
        return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, pipe);
    }

    [GeneratedRegex("^DrivePrep-[0-9a-f]{32}$")]
    private static partial Regex PipeName();
}
