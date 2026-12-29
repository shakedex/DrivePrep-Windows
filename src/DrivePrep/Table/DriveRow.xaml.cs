using System.ComponentModel;
using Microsoft.UI.Text;

namespace DrivePrep.Table;

/// <summary>One drive, with a line for each of its volumes when it has several.</summary>
public sealed partial class DriveRow : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(object), typeof(DriveRow), new PropertyMetadata(null, (row, e) => ((DriveRow)row).Changed(e)));

    string? shownLink;

    public DriveRow()
    {
        InitializeComponent();
        Lock.Content = Icons.Of("Lock");
        Lock.Hint("Unprotect");
        DriveIcon.Content = Icons.Of("Drive", 24);
        NameCell.Renamed += name => { if (Shown is { } item) _ = Window.List.Rename(item, name); };
        Status.Mount += () => { if (Shown is { } item) _ = Window.List.Mount(new[] { item }); };
        Status.RemoveLeftover += () => { if (Shown is { } item) _ = Window.List.RemoveLeftover(item); };
        Status.Stopped += () => { if (Shown is { } item) Window.List.Stop(item); };
        // The window outlives its lines.
        Loaded += (_, _) => { Window.List.PropertyChanged += ListChanged; Refresh(); };
        Unloaded += (_, _) => Window.List.PropertyChanged -= ListChanged;
    }

    /// <summary>A <see cref="DriveItem"/>.</summary>
    public object? Item { get => GetValue(ItemProperty); set => SetValue(ItemProperty, value); }
    DriveItem? Shown => Item as DriveItem;
    static MainWindow Window => MainWindow.Main;

    void Changed(DependencyPropertyChangedEventArgs e) => Refresh();
    // The list says so for every change of a drive too.
    void ListChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    void BoxClicked(object sender, RoutedEventArgs e)
    {
        if (Shown is { } item) Window.List.Select(item, Box.IsChecked == true);
    }

    void LockClicked(object sender, RoutedEventArgs e)
    {
        if (Shown is { } item) _ = Window.AskToUnprotect(item);
    }

    void Refresh()
    {
        if (Shown is not { } item) return;
        var drive = item.Drive;
        var hasLines = !item.VolumeLines.IsEmpty;

        Box.Show(!item.IsProtected);
        Box.IsChecked = Window.List.Selected.Contains(item.Key);
        Box.Spoken($"Select {item.Title}");
        Lock.Show(item.IsProtected);
        Lock.IsEnabled = !Window.List.ProtectedUnreadable;
        Lock.Spoken($"Unprotect {item.Title}");

        if (hasLines) NameCell.Set(item.ModelWords, null, false, 15, FontWeights.SemiBold);
        else NameCell.Set(item.Name, item.Volume?.Letter, item.IsUsable, 15, FontWeights.SemiBold);
        Model.Text = hasLines ? $"{item.VolumeLines.Length} volumes" : item.ModelWords;
        Model.Hint(drive.Link?.Serial is { Length: > 0 } serial ? $"Serial {serial}" : null);

        Used.Text = item.UsedWords;
        Used.FontWeight = drive.HasFiles ? FontWeights.SemiBold : FontWeights.Normal;
        UsedBar.Show(drive.IsMounted && drive.Volumes.Any(v => v.UsedBytes is not null));
        Full.Width = new GridLength(item.Fullness, GridUnitType.Star);
        Free.Width = new GridLength(1 - item.Fullness, GridUnitType.Star);

        // With several volumes, format and indexing belong to each of them.
        Format.Text = hasLines ? "" : item.FormatWords;
        Format.Tone(item.Volume is null ? Tone.Sub : Tone.Plain);
        Indexing.Show(!hasLines);
        Indexing.Set(item.Volume);

        if (shownLink != drive.Connection)
        {
            shownLink = drive.Connection;
            var tone = drive.IsSlowLink ? Tone.Warn : Tone.Plain;
            var parts = drive.Connection.Split(", ");
            LinkIcon.Tone(drive.IsSlowLink ? Tone.Warn : Tone.Sub);
            LinkIcon.Content = Icons.Of(drive.IsSlowLink ? "Turtle" : drive.Link?.Thunderbolt == true ? "Bolt" : "Plug");
            LinkName.Tone(tone);
            LinkSpeed.Tone(tone);
            LinkName.Text = parts[0];
            LinkSpeed.Say(parts.ElementAtOrDefault(1));
            LinkName.FontWeight = LinkSpeed.FontWeight = drive.IsSlowLink ? FontWeights.SemiBold : FontWeights.Normal;
        }

        var drop = item.Trace is null ? item.Speed?.Slowdown : null;
        SetSpeed(Write, item.WriteNow, "Write", drop is { } d ? $", drops to {Math.Round(d.ToMBps)}" : "");
        SetSpeed(Read, item.ReadNow, "Read", "");
        DropWords.Say(drop is null ? null : $"↓ {Math.Round(drop.Value.ToMBps)}");
        DropWords.Hint(drop is null ? null : $"Drops to {Math.Round(drop.Value.ToMBps)} MB/s after {ByteText.For(drop.Value.AfterBytes)}");
        DropSpace.Show(drop is not null);

        Status.Set(item.Status, item.Title, item);
        SetVolumes(item);
    }

    static void SetSpeed(TextBlock text, ShownSpeed speed, string what, string more)
    {
        text.Style = Look.Named(speed.MBps is null ? "TextSub" : speed.IsLive ? "TextLive" : "TextPlain");
        text.Text = speed.MBps is { } value ? $"{Math.Round(value)}" : "–";
        text.FontSize = speed.MBps is null ? 14 : 18;
        text.FontWeight = speed.MBps is null ? FontWeights.Normal : FontWeights.SemiBold;
        text.Spoken(speed.MBps is null ? $"{what} speed not tested" : $"{what} {text.Text} megabytes per second{more}");
    }

    /// <summary>Lines are kept, so a name that is being typed isn't lost.</summary>
    void SetVolumes(DriveItem item)
    {
        while (Volumes.Children.Count > item.VolumeLines.Length) Volumes.Children.RemoveAt(Volumes.Children.Count - 1);
        while (Volumes.Children.Count < item.VolumeLines.Length) Volumes.Children.Add(new VolumeRow());
        for (var n = 0; n < item.VolumeLines.Length; n++) ((VolumeRow)Volumes.Children[n]).Set(item, item.VolumeLines[n]);
        Volumes.Padding = new Thickness(0, 0, 0, item.VolumeLines.IsEmpty ? 0 : 8);
    }
}
