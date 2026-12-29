namespace DrivePrep;

public partial class App : Application
{
    readonly OnlyOne? only;
    MainWindow? window;
    Updater? updater;

    internal static bool IsDemo { get; } = Environment.GetEnvironmentVariable("DRIVEPREP_DEMO") == "1";

    internal App(OnlyOne? only)
    {
        this.only = only;
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (IsDemo)
        {
            var demo = new DemoBackend();
            Show(new DriveList(demo, Storage.Demo, isDemo: true), demo);
            return;
        }
        var source = new DriveSource();
        var helper = HelperProgram.Standard(AppInfo.Version);
        helper.Window = Show(new DriveList(new WindowsBackend(source, ProtectedDrives.Standard(), helper), Storage.Standard(), isDemo: false), source);
    }

    nint Show(DriveList list, IDisposable afterwards)
    {
        var shown = window = new MainWindow(list);
        updater = Updater.Start(list.IsDemo, () => list.IsUnfinished, shown.Close);
        if (updater is not null) shown.OfferUpdates(updater.Check);
        only?.WhenOpenedAgain(() => shown.DispatcherQueue.TryEnqueue(shown.ComeToFront));
        shown.Closed += (_, _) => { updater?.Dispose(); afterwards.Dispose(); };
        window.Activate();
        return window.Handle;
    }
}
