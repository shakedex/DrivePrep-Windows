using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DrivePrep;

/// <summary>Around a job: the PC stays awake, Windows waits with shutting down, and the end can be heard and seen.</summary>
sealed class Announcer
{
    public const string Busy = "A drive is still busy";

    readonly MainWindow window;
    readonly DriveList list;
    readonly SUBCLASSPROC proc;   // kept, or it would be collected while Windows still calls it
    readonly uint autoPlay = PInvoke.RegisterWindowMessage("QueryCancelAutoPlay");
    bool isAwake, isBlocking;

    public Announcer(MainWindow window, DriveList list)
    {
        (this.window, this.list, proc) = (window, list, Message);
        list.PropertyChanged += (_, _) => Update();
        list.Announced += Announce;
        PInvoke.SetWindowSubclass(window.Handle, proc, 1, 0);
    }

    void Update()
    {
        if (isAwake != list.KeepsAwake)
        {
            isAwake = list.KeepsAwake;
            PInvoke.SetThreadExecutionState(isAwake ? EXECUTION_STATE.ES_CONTINUOUS | EXECUTION_STATE.ES_SYSTEM_REQUIRED : EXECUTION_STATE.ES_CONTINUOUS);   // lasts until this thread changes it
        }
        if (isBlocking != list.IsUnfinished)
        {
            isBlocking = list.IsUnfinished;
            if (isBlocking) PInvoke.ShutdownBlockReasonCreate(window.Handle, Busy); else PInvoke.ShutdownBlockReasonDestroy(window.Handle);
        }
    }

    LRESULT Message(HWND handle, uint message, WPARAM wide, LPARAM @long, nuint id, nuint data)
    {
        if (message == PInvoke.WM_QUERYENDSESSION && list.IsUnfinished) return default;
        // A freshly formatted drive is no reason for Windows to open a window over this one.
        if (message == autoPlay && list.KeepsAwake) return new LRESULT(1);
        return PInvoke.DefSubclassProc(handle, message, wide, @long);
    }

    void Announce(string words, bool good)
    {
        PInvoke.MessageBeep(good ? MESSAGEBOX_STYLE.MB_ICONINFORMATION : MESSAGEBOX_STYLE.MB_ICONERROR);
        FrameworkElementAutomationPeer.FromElement(window.Content)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.All, words, "job");
        if (PInvoke.GetForegroundWindow() == window.Handle) return;
        try
        {
            var toast = new XmlDocument();
            toast.LoadXml("<toast><visual><binding template='ToastGeneric'><text/></binding></visual><audio silent='true'/></toast>");
            toast.GetElementsByTagName("text")[0].InnerText = words;
            ToastNotificationManager.CreateToastNotifier(AppInfo.Id).Show(new ToastNotification(toast));
        }
        catch (Exception) { }   // turned off, or not installed: the window still says it
    }
}
