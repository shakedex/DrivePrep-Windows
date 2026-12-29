using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace DrivePrep.Table;

/// <summary>A name with its letter and a pencil. Enter and leaving the field keep what was typed, Esc doesn't.</summary>
public sealed partial class NameCell : UserControl
{
    string name = "";

    public NameCell()
    {
        InitializeComponent();
        Pencil.Content = Icons.Of("Pencil", 14);
        Pencil.Hint("Rename");
        SizeChanged += (_, _) => FitName();
    }

    public event Action<string>? Renamed;

    public void Set(string newName, char? letter, bool canRename, double size, Windows.UI.Text.FontWeight weight)
    {
        name = newName;
        NameText.Text = name.Length == 0 ? "No name" : name;
        NameText.Tone(name.Length == 0 ? Tone.Sub : Tone.Plain);
        (NameText.FontSize, NameText.FontWeight, LetterText.FontSize) = (size, weight, size);
        LetterText.Say(letter is null ? null : $"({letter}:)");
        Pencil.Show(canRename);
        Pencil.Spoken($"Rename {name}".Trim());
        Box.Spoken($"New name for {name}".Trim());
        FitName();
    }

    /// <summary>A long name is cut, so the letter and the pencil stay.</summary>
    void FitName()
    {
        if (ActualWidth <= 0) return;
        var others = (LetterText.Text.Length > 0 ? 36 : 0) + (Pencil.Visibility == Visibility.Visible ? 32 : 0);
        NameText.MaxWidth = Math.Max(40, ActualWidth - others);
    }

    void StartTyping(object sender, RoutedEventArgs e)
    {
        Box.Text = name;
        Shown.Show(false);
        Box.Show(true);
        Box.Focus(FocusState.Programmatic);
        Box.SelectAll();
    }

    void KeyPressed(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
        e.Handled = true;
        Finish(keep: e.Key == VirtualKey.Enter);
        Pencil.Focus(FocusState.Programmatic);
    }

    void FocusLeft(object sender, RoutedEventArgs e) => Finish(keep: true);

    void Finish(bool keep)
    {
        if (Box.Visibility != Visibility.Visible) return;
        Shown.Show(true);
        Box.Show(false);
        if (keep) Renamed?.Invoke(Box.Text);
    }
}
