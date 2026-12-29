using System.ComponentModel;

namespace DrivePrep.Dialogs;

/// <summary>The folders, and a button to put them on the selected drives.</summary>
public sealed partial class FoldersPanel : UserControl
{
    readonly DriveList list;
    readonly Button add = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Style = Look.Named("AccentButtonStyle") };

    public FoldersPanel(DriveList list, Action close)
    {
        this.list = list;
        Width = 320;
        IsTabStop = true;   // it takes the focus itself, so a stray key doesn't replace the first name
        UseSystemFocusVisuals = false;
        this.Spoken("Folders");
        add.Click += (_, _) => { _ = list.AddFolders(); close(); };
        Content = new StackPanel { Spacing = 16, Children = { new FolderEditor(list), add } };
        Refresh();
        Loaded += (_, _) => { list.PropertyChanged += ListChanged; Focus(FocusState.Programmatic); };
        Unloaded += (_, _) => list.PropertyChanged -= ListChanged;
    }

    void ListChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        var usable = list.Usable;
        add.Content = usable.Count == 1 ? $"Add to {usable[0].Title}" : $"Add to {usable.Count} Drives";
        add.IsEnabled = usable.Count > 0 && !list.FolderPaths.IsEmpty && list.FolderProblem is null;
    }
}
