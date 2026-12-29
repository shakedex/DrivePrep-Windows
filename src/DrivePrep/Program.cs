using Microsoft.UI.Dispatching;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DrivePrep;

static class Program
{
    [STAThread]
    static void Main()
    {
        // A development build works on drives like the real one, so it only starts on a computer that is marked for testing.
        if (AppInfo.Version == "0.0.0") TestMachine.Require(words => PInvoke.MessageBox(default, words, "DrivePrep", MESSAGEBOX_STYLE.MB_ICONERROR));

        var isDemo = App.IsDemo;
        using var only = isDemo ? null : OnlyOne.Claim();
        if (only is null && !isDemo) return;
        InUse.Tell();
        if (!isDemo) PInvoke.SetCurrentProcessExplicitAppUserModelID(AppInfo.Id);   // the Start menu entry has the same

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(start =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(only);
        });
    }
}
