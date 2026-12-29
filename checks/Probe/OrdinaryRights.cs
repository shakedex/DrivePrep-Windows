using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Console;
using Windows.Win32.System.Threading;

/// <summary>Starts this tool again without administrator rights, as the app's window runs.</summary>
static unsafe class OrdinaryRights
{
    public static int Run(string[] args)
    {
        SAFER_LEVEL_HANDLE level;
        Check(PInvoke.SaferCreateLevel(PInvoke.SAFER_SCOPEID_MACHINE, PInvoke.SAFER_LEVELID_NORMALUSER, PInvoke.SAFER_LEVEL_OPEN, &level, null));
        HANDLE token;
        Check(PInvoke.SaferComputeTokenFromLevel(level, default, &token, 0, null));

        var sid = stackalloc byte[68];   // SECURITY_MAX_SID_SIZE
        uint size = 68;
        Check(PInvoke.CreateWellKnownSid(WELL_KNOWN_SID_TYPE.WinMediumLabelSid, default, new PSID(sid), &size));
        var label = new TOKEN_MANDATORY_LABEL { Label = new() { Sid = new PSID(sid), Attributes = (uint)PInvoke.SE_GROUP_INTEGRITY } };
        Check(PInvoke.SetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenIntegrityLevel, &label, (uint)sizeof(TOKEN_MANDATORY_LABEL) + size));

        var start = new STARTUPINFOW
        {
            cb = (uint)sizeof(STARTUPINFOW), dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES,
            hStdInput = PInvoke.GetStdHandle(STD_HANDLE.STD_INPUT_HANDLE), hStdOutput = PInvoke.GetStdHandle(STD_HANDLE.STD_OUTPUT_HANDLE), hStdError = PInvoke.GetStdHandle(STD_HANDLE.STD_ERROR_HANDLE),
        };
        foreach (var handle in new[] { start.hStdInput, start.hStdOutput, start.hStdError })
            PInvoke.SetHandleInformation(handle, (uint)HANDLE_FLAGS.HANDLE_FLAG_INHERIT, HANDLE_FLAGS.HANDLE_FLAG_INHERIT);
        var line = $"\"{Environment.ProcessPath}\" \"{typeof(OrdinaryRights).Assembly.Location}\" {string.Join(' ', args.Select(a => $"\"{a}\""))}\0".ToCharArray();
        PROCESS_INFORMATION process;
        fixed (char* command = line)
            Check(PInvoke.CreateProcessAsUser(token, default, command, null, null, true, 0, null, default, &start, &process));
        PInvoke.WaitForSingleObject(process.hProcess, PInvoke.INFINITE);
        uint code;
        PInvoke.GetExitCodeProcess(process.hProcess, &code);
        return (int)code;
    }

    static void Check(BOOL worked) { if (!worked) throw new Win32Exception(Marshal.GetLastPInvokeError()); }
}
