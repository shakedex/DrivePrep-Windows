using System.Runtime.InteropServices;

// WinSparkle comes from this app's own folder and nowhere else. Calls to Windows say for themselves where they go.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]

namespace DrivePrep;

/// <summary>The parts of winsparkle.h this app uses. It is no part of Windows, so CsWin32 can't write these.</summary>
static unsafe partial class WinSparkle
{
    const string File = "WinSparkle.dll";

    [LibraryImport(File, EntryPoint = "win_sparkle_set_appcast_url", StringMarshalling = StringMarshalling.Utf8)] public static partial void SetFeed(string url);
    /// <summary>0 when it is no key.</summary>
    [LibraryImport(File, EntryPoint = "win_sparkle_set_eddsa_public_key", StringMarshalling = StringMarshalling.Utf8)] public static partial int SetKey(string key);
    [LibraryImport(File, EntryPoint = "win_sparkle_set_app_details", StringMarshalling = StringMarshalling.Utf16)] public static partial void SetApp(string company, string name, string version);
    [LibraryImport(File, EntryPoint = "win_sparkle_set_lang", StringMarshalling = StringMarshalling.Utf8)] public static partial void SetLanguage(string language);
    [LibraryImport(File, EntryPoint = "win_sparkle_set_automatic_check_for_updates")] public static partial void SetAutomatic(int on);
    /// <summary>-1 when it never looked.</summary>
    [LibraryImport(File, EntryPoint = "win_sparkle_get_last_check_time")] public static partial long LastCheck();
    [LibraryImport(File, EntryPoint = "win_sparkle_set_can_shutdown_callback")] public static partial void SetMayClose(delegate* unmanaged[Cdecl]<int> ask);
    [LibraryImport(File, EntryPoint = "win_sparkle_set_shutdown_request_callback")] public static partial void SetClose(delegate* unmanaged[Cdecl]<void> close);
    [LibraryImport(File, EntryPoint = "win_sparkle_init")] public static partial void Start();
    [LibraryImport(File, EntryPoint = "win_sparkle_cleanup")] public static partial void Stop();
    [LibraryImport(File, EntryPoint = "win_sparkle_check_update_with_ui")] public static partial void Check();
    [LibraryImport(File, EntryPoint = "win_sparkle_check_update_without_ui")] public static partial void CheckQuietly();
}
