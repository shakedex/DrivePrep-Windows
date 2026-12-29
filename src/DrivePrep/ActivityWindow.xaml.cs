using System.ComponentModel;
using System.Text;
using Microsoft.UI.Windowing;
using Microsoft.Windows.Storage.Pickers;

namespace DrivePrep;

/// <summary>Every job, newest first, and the full error of the selected one.</summary>
public sealed partial class ActivityWindow : Window
{
    readonly ActivityLog log;
    List<Activity> shown = [];

    public ActivityWindow(DriveList list)
    {
        log = list.Activity;
        InitializeComponent();
        Title = Bar.Title = list.IsDemo ? "Activity Demo" : "Activity";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        ExportButton.Content = Icons.With("Export", "Export");
        ExportButton.Spoken("Export");
        ExportButton.Hint("Save as a spreadsheet");
        CopyButton.Content = Icons.With("Copy", "Copy Details");
        CopyButton.Spoken("Copy Details");
        Root.Loaded += (_, _) =>
        {
            var scale = Root.XamlRoot.RasterizationScale;
            var presenter = (OverlappedPresenter)AppWindow.Presenter;
            presenter.PreferredMinimumWidth = (int)(900 * scale);
            presenter.PreferredMinimumHeight = (int)(400 * scale);
            AppWindow.Resize(new((int)(1100 * scale), (int)(560 * scale)));
        };
        log.PropertyChanged += LogChanged;
        Closed += (_, _) => log.PropertyChanged -= LogChanged;
        Refresh();
    }

    void LogChanged(object? sender, PropertyChangedEventArgs e) => Refresh();
    void SearchTyped(object sender, TextChangedEventArgs e) => Refresh();

    void Refresh()
    {
        var selected = (Rows.SelectedItem as Activity)?.Id;
        shown = [.. log.Entries.Where(e => e.Matches(Search.Text))];
        Rows.ItemsSource = shown;
        Rows.SelectedItem = shown.FirstOrDefault(e => e.Id == selected);
        Nothing.Say(log.Entries.Count == 0 ? "No activity" : shown.Count == 0 ? "No results" : null);
        Trouble.Say(log.CannotRead ? "Some entries can’t be read" : log.CannotSave ? "Not being saved" : null);
        ExportButton.IsEnabled = shown.Count > 0;
        ShowDetails();
    }

    void RowSelected(object sender, SelectionChangedEventArgs e) => ShowDetails();

    void ShowDetails()
    {
        var report = (Rows.SelectedItem as Activity)?.Report;
        Details.Show(report is not null);
        Report.Text = report ?? "";
    }

    void RowShown(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (e.Item is Activity entry) e.ItemContainer.Spoken(string.Join(", ", new[] { entry.Drive, entry.Job, entry.Result, entry.Reason, $"{entry.Date.LocalDateTime:g}" }.OfType<string>()));
    }

    void CopyClicked(object sender, RoutedEventArgs e) => MainWindow.Copy(Report.Text);

    async void ExportClicked(object sender, RoutedEventArgs e)
    {
        var entries = shown;
        var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = "DrivePrep Activity", DefaultFileExtension = ".csv" };
        picker.FileTypeChoices.Add("CSV", [".csv"]);
        try
        {
            if (await picker.PickSaveFileAsync() is not { } file) return;
            // The text brings its own mark for Excel.
            await File.WriteAllTextAsync(file.Path, ActivityCsv.Text(entries), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception error)
        {
            await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Couldn’t export", Content = error.Message, CloseButtonText = "OK" }.ShowAsync();
        }
    }
}
