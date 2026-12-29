using Microsoft.UI.Text;

namespace DrivePrep.Dialogs;

/// <summary>What a drive is called and holds now, and its new name.</summary>
public sealed partial class FormatLine : UserControl
{
    string? given;

    public FormatLine(FormatRow row)
    {
        Row = row;
        InitializeComponent();
        Arrow.Content = Icons.Of("Arrow");
        Refresh(isLast: false);
    }

    internal FormatRow Row { get; }

    internal void Refresh(bool isLast)
    {
        Line.BorderThickness = new Thickness(0, 0, 0, isLast ? 0 : 1);
        OldNames.Text = Row.OldNames;
        OldNames.Tone(Row.Item.VolumeName.Length == 0 && Row.Item.VolumeLines.IsEmpty ? Tone.Sub : Tone.Plain);
        Letter.Say(Row.Item.VolumeLines.IsEmpty && Row.Item.Volume?.Letter is { } letter ? $"({letter}:)" : null);
        Model.Text = Row.Model;
        Contents.Text = Row.Contents;
        Contents.Tone(Row.IsLoss ? Tone.Bad : Tone.Sub);
        Contents.FontWeight = Row.IsLoss ? FontWeights.SemiBold : FontWeights.Normal;
        // Only a new name from outside. What was just typed hasn't always reached the row yet.
        if (given != Row.NewName) Box.Text = given = Row.NewName;
        Box.Spoken($"New name for {Row.Item.Title}");
        Problem.Say(Row.Problem);
    }

    void Typed(object sender, TextChangedEventArgs e) => TakeName();

    /// <summary>The name in the field is the one that counts.</summary>
    internal void TakeName() => Row.NewName = given = Box.Text;
}
