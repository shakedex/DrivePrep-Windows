using Windows.Win32;
using Windows.Win32.Foundation;
using DrivePrep.Dialogs;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace DrivePrep;

/// <summary>Every drive in a line, and a toolbar for the selected ones.</summary>
public sealed partial class MainWindow : Window
{
    const string Help = "https://github.com/shakedex/DrivePrep-Windows#readme";

    readonly CancellationTokenSource closing = new();
    readonly Announcer announcer;
    ActivityWindow? activity;
    bool isSyncing, isAsking, mayClose;
    string? shownProtect;
    Action? checkForUpdates;

    public MainWindow(DriveList list)
    {
        (List, main) = (list, this);
        InitializeComponent();
        Title = Bar.Title = list.IsDemo ? "DrivePrep Demo" : "DrivePrep";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "DrivePrep.ico"));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;

        FormatButton.Content = Icons.With("Eraser", "Format");
        IndexingButton.Content = Icons.With("Search", "Indexing Off", shield: true);
        FoldersButton.Content = Icons.With("FolderAdd", "Folders");
        SpeedButton.Content = Icons.With("Gauge", "Speed Test", menu: true);
        EjectButton.Content = Icons.With("Eject", "Eject");
        MoreButton.Content = Icons.Of("More");
        MoreButton.Spoken("More");
        MoreButton.Hint("More");
        foreach (var (button, words) in new[] { (FormatButton, "Format"), (IndexingButton, "Indexing Off"), (FoldersButton, "Folders"), (SpeedButton, "Speed Test"), (EjectButton, "Eject") })
            button.Spoken(words);
        EjectButton.Hint("Ctrl+E");
        MountItem.Icon = (IconElement)Icons.Of("Shield", 16);
        CopyItem.Icon = (IconElement)Icons.Of("Copy", 16);
        ActivityItem.Icon = (IconElement)Icons.Of("Clock", 16);
        UpdateItem.Icon = (IconElement)Icons.Of("Update", 16);
        HelpItem.Icon = (IconElement)Icons.Of("Help", 16);
        LockedIcon.Tone(Tone.Warn);
        LockedIcon.Content = Icons.Of("Warn");
        foreach (var size in DriveList.TestSizes)
        {
            var item = new MenuFlyoutItem { Text = $"{size} GB" };
            item.Click += (_, _) => _ = List.TestSpeed(size);
            Sizes.Items.Add(item);
        }
        Rows.ItemsSource = list.Drives;

        announcer = new Announcer(this, list);
        list.PropertyChanged += (_, _) => Refresh();
        AppWindow.Closing += Closing;
        Closed += (_, _) => { closing.Cancel(); activity?.Close(); };
        // Files may have been copied while another window was in front.
        Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated && List.HasLooked) _ = List.Look(); };
        Root.Loaded += (_, _) =>
        {
            Fit();
            Refresh();
            _ = List.Watch(closing.Token);
        };
    }

    static MainWindow? main;
    public static MainWindow Main => main ?? throw new InvalidOperationException("There is no window yet");
    public DriveList List { get; }
    internal HWND Handle => new(WinRT.Interop.WindowNative.GetWindowHandle(this));

    void Fit()
    {
        var scale = Root.XamlRoot.RasterizationScale;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.PreferredMinimumWidth = (int)(1140 * scale);
        presenter.PreferredMinimumHeight = (int)(400 * scale);
        var room = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Resize(new((int)Math.Min(1280 * scale, room.Width), (int)Math.Min(780 * scale, room.Height)));
    }

    internal void OfferUpdates(Action check)
    {
        checkForUpdates = check;
        Refresh();
    }

    internal void ComeToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        PInvoke.SetForegroundWindow(Handle);
    }

    // Showing

    void Refresh()
    {
        Subtitle.Text = List.Subtitle;
        var hasDrives = List.HasLooked && List.Drives.Count > 0;
        Table.Show(hasDrives);
        Looking.Show(!List.HasLooked);
        Looking.IsActive = !List.HasLooked;
        Nothing.Show(List.HasLooked && !hasDrives);
        NothingWords.Text = List.CannotRead ? "Can’t read the drives" : "No drives";
        NothingIcon.Tone(List.CannotRead ? Tone.Warn : Tone.Sub);
        NothingIcon.Content ??= Icons.Of("Drive", 48);
        TryAgain.Show(List.CannotRead);
        LockedBar.Show(List.ProtectedUnreadable);

        var canFormat = List.Free.Count > 0;
        // Uses the accent style only while enabled.
        FormatButton.Style = Look.Named(canFormat ? "AccentButtonStyle" : "SubtleButtonStyle");
        FormatButton.IsEnabled = canFormat;
        IndexingButton.IsEnabled = List.Indexable.Count > 0;
        FoldersButton.IsEnabled = SpeedButton.IsEnabled = List.Usable.Count > 0;
        EjectButton.IsEnabled = List.Ejectable.Count > 0;
        var protect = List.Unlockable is null ? "Protect" : "Unprotect";
        if (shownProtect != protect)
        {
            shownProtect = protect;
            ProtectButton.Content = Icons.With(protect == "Protect" ? "LockOutline" : "Unlock", protect);
            ProtectButton.Spoken(protect);
        }
        ProtectButton.IsEnabled = List.Unlockable is not null || List.Protectable.Count > 0;
        MountItem.IsEnabled = List.Mountable.Count > 0;
        CopyItem.IsEnabled = List.Reports is not null;
        UpdateItem.IsEnabled = checkForUpdates is not null && !List.IsUnfinished;

        var open = List.Drives.Where(d => !d.IsProtected).ToList();
        AllBox.IsEnabled = open.Count > 0;
        AllBox.IsChecked = open.Count > 0 && open.All(d => List.Selected.Contains(d.Key));
        ShowSelection();
        foreach (var item in List.Drives) (Rows.ContainerFromItem(item) as ListViewItem)?.Spoken(item.Spoken);
    }

    void RowShown(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is not DriveItem item) return;
        e.ItemContainer.Spoken(item.Spoken);
        e.ItemContainer.ContextRequested -= RowMenu;
        e.ItemContainer.ContextRequested += RowMenu;
    }

    /// <summary>Copy Details, on a drive that has something to copy.</summary>
    void RowMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        if ((sender as ListViewItem)?.Content is not DriveItem item || item.Report(AppInfo.Version, AppInfo.WindowsVersion) is not { } report) return;
        var copy = new MenuFlyoutItem { Text = "Copy Details", Icon = (IconElement)Icons.Of("Copy", 16) };
        copy.Click += (_, _) => Copy(report);
        var menu = new MenuFlyout { Items = { copy } };
        if (e.TryGetPosition(sender, out var at)) menu.ShowAt(sender, at); else menu.ShowAt((FrameworkElement)sender);
        e.Handled = true;
    }

    // Selecting. The list knows what is selected; the table shows it.

    void ShowSelection()
    {
        var wanted = List.Targets;
        var shown = Rows.SelectedItems.OfType<DriveItem>().ToList();
        if (wanted.ToHashSet().SetEquals(shown)) return;
        isSyncing = true;
        foreach (var item in shown.Except(wanted)) Rows.SelectedItems.Remove(item);
        foreach (var item in wanted.Except(shown)) Rows.SelectedItems.Add(item);
        isSyncing = false;
    }

    void RowsSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!isSyncing) List.SelectOnly(Rows.SelectedItems.OfType<DriveItem>());
    }

    void RowsKey(object sender, KeyRoutedEventArgs e)
    {
        var isControl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key != VirtualKey.A || !isControl || e.OriginalSource is TextBox) return;
        // Its own would take the protected drives too.
        List.SelectAll(true);
        e.Handled = true;
    }

    void AllClicked(object sender, RoutedEventArgs e) => List.SelectAll(AllBox.IsChecked == true);

    // The toolbar

    async void FormatClicked(object sender, RoutedEventArgs e)
    {
        using var draft = new FormatDraft(List);
        await Ask(new FormatDialog(draft, List));
    }

    void IndexingClicked(object sender, RoutedEventArgs e) => _ = List.IndexingOff();
    void EjectClicked(object sender, RoutedEventArgs e) => _ = List.Eject(List.Ejectable);
    void MountClicked(object sender, RoutedEventArgs e) => _ = List.Mount(List.Mountable);
    void TryAgainClicked(object sender, RoutedEventArgs e) => _ = List.Look();
    void UpdateClicked(object sender, RoutedEventArgs e) => checkForUpdates?.Invoke();
    void HelpClicked(object sender, RoutedEventArgs e) => _ = Launcher.LaunchUriAsync(new Uri(Help));
    void CopyClicked(object sender, RoutedEventArgs e) { if (List.Reports is { } reports) Copy(reports); }

    void ProtectClicked(object sender, RoutedEventArgs e)
    {
        if (List.Unlockable is { } item) _ = AskToUnprotect(item); else List.Protect();
    }

    void FoldersOpening(object sender, object e) => FoldersFlyout.Content = new FoldersPanel(List, FoldersFlyout.Hide);

    void ShowProtectedFile(object sender, RoutedEventArgs e) =>
        _ = Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(List.ProtectedFile));

    void ActivityClicked(object sender, RoutedEventArgs e) => ShowActivity();

    void ShowActivity()
    {
        if (activity is null)
        {
            activity = new ActivityWindow(List);
            activity.Closed += (_, _) => activity = null;
        }
        activity.Activate();
    }

    void EjectKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        e.Handled = true;
        if (!isAsking) _ = List.Eject(List.Ejectable);
    }

    void ActivityKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs e)
    {
        e.Handled = true;
        ShowActivity();
    }

    internal static void Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
        Clipboard.Flush();   // so it is still there after quitting
    }

    // Asking. One question at a time.

    async Task<ContentDialogResult> Ask(ContentDialog dialog)
    {
        if (isAsking) return ContentDialogResult.None;
        isAsking = true;
        try
        {
            dialog.XamlRoot = Root.XamlRoot;
            return await dialog.ShowAsync();
        }
        finally { isAsking = false; }
    }

    public async Task AskToUnprotect(DriveItem item)
    {
        var answer = await Ask(new ContentDialog
        {
            Title = $"Unprotect {item.Title}?",
            Content = "It can be erased again.",
            PrimaryButtonText = "Unprotect",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        });
        if (answer == ContentDialogResult.Primary) List.Unprotect(item);
    }

    /// <summary>Quitting during a job would leave an incomplete drive or a large test file.</summary>
    async void Closing(AppWindow sender, AppWindowClosingEventArgs e)
    {
        if (mayClose || !List.IsUnfinished) return;
        e.Cancel = true;
        var answer = await Ask(new ContentDialog
        {
            Title = Announcer.Busy,
            PrimaryButtonText = "Finish Up and Quit",
            CloseButtonText = "Keep Going",
            DefaultButton = ContentDialogButton.Close,
        });
        if (answer != ContentDialogResult.Primary) return;
        await List.WindDown();
        mayClose = true;
        Close();
    }
}
