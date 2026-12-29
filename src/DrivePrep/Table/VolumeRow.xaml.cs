using Microsoft.UI.Text;

namespace DrivePrep.Table;

/// <summary>One volume of a drive that has several, in the same columns as the drive.</summary>
public sealed partial class VolumeRow : UserControl
{
    DriveItem? item;
    Volume? volume;

    public VolumeRow()
    {
        InitializeComponent();
        Inside.Content = Icons.Of("Inside", 16);
        NameCell.Renamed += name => { if (item is not null) _ = MainWindow.Main.List.Rename(item, name); };
        Status.Mount += () => { if (item is not null) _ = MainWindow.Main.List.Mount(new[] { item }, volume?.Id); };
    }

    internal void Set(DriveItem newItem, Volume newVolume)
    {
        (item, volume) = (newItem, newVolume);
        // The one the toolbar works on, and the only one that can be renamed.
        var isMain = volume.Id == item.Volume?.Id;
        var name = isMain ? item.Name : volume.Name;
        NameCell.Set(name, volume.Letter, isMain && item.IsUsable, 14, FontWeights.Medium);
        var tone = volume.IsMounted ? Tone.Plain : Tone.Sub;
        Used.Tone(tone);
        Used.Text = volume.UsedWords();
        Format.Tone(tone);
        Format.Text = volume.Filesystem;
        Indexing.Set(volume);
        Status.Set(item.StatusOf(volume), name.Length == 0 ? "volume" : name);
    }
}
