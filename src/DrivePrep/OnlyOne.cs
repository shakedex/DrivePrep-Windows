using Windows.Win32;

namespace DrivePrep;

/// <summary>Opening the app twice shows the window that is already there. Two of them could work on the same drive.</summary>
sealed class OnlyOne : IDisposable
{
    readonly Mutex first;
    readonly EventWaitHandle show = new(false, EventResetMode.AutoReset, @"Local\DrivePrep.Show");

    OnlyOne(Mutex first) => this.first = first;

    /// <summary>Null when another one is open. That one comes to the front.</summary>
    public static OnlyOne? Claim()
    {
        var claim = new OnlyOne(new Mutex(false, @"Local\DrivePrep.First", out var isFirst));
        if (isFirst) return claim;
        PInvoke.AllowSetForegroundWindow(PInvoke.ASFW_ANY);
        claim.show.Set();
        claim.Dispose();
        return null;
    }

    /// <summary>Calls back whenever the app is opened again.</summary>
    public void WhenOpenedAgain(Action bringToFront) =>
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => bringToFront(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        show.Dispose();
        first.Dispose();
    }
}
