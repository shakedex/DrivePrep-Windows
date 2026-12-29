using System.ComponentModel;

namespace DrivePrep.Dialogs;

/// <summary>The selected drives with their new names, how to format them, and one red button.</summary>
public sealed partial class FormatDialog : ContentDialog
{
    static readonly DiskFormat[] All = [DiskFormat.ExFat, DiskFormat.Ntfs];

    readonly FormatDraft draft;
    readonly DriveList list;

    public FormatDialog(FormatDraft draft, DriveList list)
    {
        (this.draft, this.list) = (draft, list);
        InitializeComponent();
        NumberButton.Content = Icons.With("Number", "Number");
        NumberButton.Spoken("Number");
        NumberButton.Hint("Number the rest like the first");
        foreach (var format in All) Formats.Items.Add(format.Label());
        Formats.SelectedIndex = Array.IndexOf(All, draft.Format);
        foreach (var row in draft.Rows) Drives.Children.Add(new FormatLine(row));
        Refresh();
        draft.PropertyChanged += DraftChanged;
        Closed += (_, _) => draft.PropertyChanged -= DraftChanged;
        Opened += (_, _) => _ = draft.Refresh();
    }

    void DraftChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        if (draft.ShouldClose) { Hide(); return; }
        foreach (var gone in Drives.Children.Cast<FormatLine>().Where(l => !draft.Rows.Contains(l.Row)).ToList()) Drives.Children.Remove(gone);
        foreach (var line in Drives.Children.Cast<FormatLine>()) line.Refresh(isLast: line.Row == draft.Rows[^1]);

        TitleWords.Text = draft.Title;
        this.Spoken(draft.Title);
        PrimaryButtonText = draft.EraseLabel;
        IsPrimaryButtonEnabled = draft.CanErase;
        NumberButton.Show(draft.Rows.Count > 1);
        NumberButton.IsEnabled = draft.CanNumber;
        IndexingBox.IsEnabled = draft.CanTurnIndexingOff;
        IndexingBox.IsChecked = draft.IndexingOff;
        FoldersBox.IsChecked = draft.AddsFolders;
        if (draft.AddsFolders) Folders.Content ??= new FolderEditor(list); else Folders.Content = null;
        Folders.Show(draft.AddsFolders);
    }

    void TakeNames()
    {
        foreach (var line in Drives.Children.Cast<FormatLine>().ToList()) line.TakeName();
    }

    void NumberClicked(object sender, RoutedEventArgs e)
    {
        TakeNames();
        draft.Number();
    }

    void FormatPicked(object sender, SelectionChangedEventArgs e) { if (Formats.SelectedIndex >= 0) draft.Format = All[Formats.SelectedIndex]; }
    void IndexingClicked(object sender, RoutedEventArgs e) => draft.IndexingOff = IndexingBox.IsChecked == true;
    void FoldersClicked(object sender, RoutedEventArgs e) => draft.AddsFolders = FoldersBox.IsChecked == true;
    void EraseClicked(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        TakeNames();
        if (draft.CanErase) _ = draft.Erase(); else e.Cancel = true;
    }
}
