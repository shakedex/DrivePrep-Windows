using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace DrivePrep.Dialogs;

/// <summary>The folders to add, edited in place.</summary>
public sealed partial class FolderEditor : UserControl
{
    readonly DriveList list;

    public FolderEditor(DriveList list)
    {
        this.list = list;
        InitializeComponent();
        NewFolder.Content = Icons.With("Plus", "New Folder");
        NewFolder.Spoken("New Folder");
        Draw(null);
        Refresh();
        Loaded += (_, _) => list.PropertyChanged += ListChanged;
        Unloaded += (_, _) => list.PropertyChanged -= ListChanged;
    }

    void ListChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void Refresh()
    {
        Problem.Say(list.FolderProblem);
        Unsaved.Show(list.FoldersCannotBeSaved);
    }

    void NewFolderClicked(object sender, RoutedEventArgs e) => Add(list.Folders);

    void Add(ObservableCollection<Folder> to)
    {
        var folder = new Folder("");
        to.Add(folder);
        Draw(folder);
    }

    /// <summary>Drawn again only when a folder is added or removed, never while typing.</summary>
    void Draw(Folder? typeIn)
    {
        Lines.Children.Clear();
        Draw(list.Folders, 0, typeIn);
    }

    void Draw(ObservableCollection<Folder> folders, int depth, Folder? typeIn)
    {
        foreach (var folder in folders)
        {
            var line = new Grid { ColumnSpacing = 8, Margin = new Thickness(depth * 22, 0, 0, 4) };
            foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            var icon = new ContentControl { Content = Icons.Of("Folder") };
            icon.Tone(Tone.Sub);
            var name = new TextBox { Text = folder.Name, PlaceholderText = "Name" };
            name.Spoken("Folder name");
            name.TextChanged += (_, _) =>
            {
                if (name.Text == folder.Name) return;
                folder.Name = name.Text;
                list.SaveFoldersSoon();
            };
            var add = Small("Plus", "Add a folder inside", folder, () => Add(folder.Children));
            var remove = Small("Trash", "Remove", folder, () =>
            {
                folders.Remove(folder);
                list.SaveFoldersSoon();
                Draw(null);
            });
            foreach (var (part, column) in new (FrameworkElement, int)[] { (icon, 0), (name, 1), (add, 2), (remove, 3) })
            {
                Grid.SetColumn(part, column);
                line.Children.Add(part);
            }
            Lines.Children.Add(line);
            if (folder == typeIn) name.Loaded += (_, _) => name.Focus(FocusState.Programmatic);
            Draw(folder.Children, depth + 1, typeIn);
        }
    }

    static Button Small(string icon, string words, Folder folder, Action click)
    {
        var button = new Button { Style = Look.Named("SmallButton"), Content = Icons.Of(icon, 16), VerticalAlignment = VerticalAlignment.Center };
        button.Hint(words);
        button.Spoken($"{words} {folder.Name}".Trim());
        button.Click += (_, _) => click();
        return button;
    }
}
