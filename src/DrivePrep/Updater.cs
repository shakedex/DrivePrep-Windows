using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace DrivePrep;

/// <summary>
/// Updates from the GitHub releases. WinSparkle shows its own windows and always asks before it installs. It refuses an
/// installer that wasn't signed with the update key.
/// </summary>
sealed unsafe class Updater : IDisposable
{
    static Updater? current;   // WinSparkle calls back without saying whom

    readonly DispatcherQueue window;
    readonly Func<bool> isBusy;
    readonly Action close;
    readonly DispatcherQueueTimer timer;

    /// <summary>Null when this copy gets no updates.</summary>
    public static Updater? Start(bool isDemo, Func<bool> isBusy, Action close)
    {
        if (current is not null || !Updates.IsOffered(AppInfo.Version, isDemo)) return null;
        var built = typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value);
        if (built.GetValueOrDefault("UpdateFeed") is not { Length: > 0 } feed || built.GetValueOrDefault("UpdateKey") is not { Length: > 0 } key) return null;
        WinSparkle.SetFeed(feed);
        if (WinSparkle.SetKey(key) == 0) return null;   // without a key, any installer would be accepted
        return current = new(isBusy, close);
    }

    Updater(Func<bool> isBusy, Action close)
    {
        (this.isBusy, this.close, window) = (isBusy, close, DispatcherQueue.GetForCurrentThread());
        WinSparkle.SetApp("shakedex", "DrivePrep", AppInfo.Version);
        WinSparkle.SetLanguage("en");
        WinSparkle.SetAutomatic(0);   // its own timer knows nothing about drives
        WinSparkle.SetMayClose(&MayClose);
        WinSparkle.SetClose(&Close);
        WinSparkle.Start();

        timer = window.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(20);
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromMinutes(10);
            var last = WinSparkle.LastCheck();
            if (Updates.IsDue(last < 0 ? null : DateTimeOffset.FromUnixTimeSeconds(last), DateTimeOffset.UtcNow, isBusy())) WinSparkle.CheckQuietly();
        };
        timer.Start();
    }

    public void Check()
    {
        if (!isBusy()) WinSparkle.Check();
    }

    /// <summary>Asked right before the installer starts, on a thread of WinSparkle's own.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int MayClose()
    {
        try
        {
            if (current is not { } updater) return 0;
            var answer = new TaskCompletionSource<bool>();
            if (!updater.window.TryEnqueue(() => answer.TrySetResult(!updater.isBusy()))) return 0;
            return answer.Task.Wait(TimeSpan.FromSeconds(5)) && answer.Task.Result ? 1 : 0;
        }
        catch (Exception) { return 0; }   // refuse when uncertain
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Close()
    {
        try { if (current is { } updater) updater.window.TryEnqueue(() => updater.close()); } catch (Exception) { }
    }

    public void Dispose()
    {
        timer.Stop();
        current = null;
        WinSparkle.Stop();
    }
}
