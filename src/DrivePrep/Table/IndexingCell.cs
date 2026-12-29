namespace DrivePrep.Table;

/// <summary>Off, On, or a dash where Windows has no such setting.</summary>
public sealed partial class IndexingCell : UserControl
{
    readonly ContentControl check = new() { Content = Icons.Of("Check", 16) };
    readonly TextBlock words = new() { VerticalAlignment = VerticalAlignment.Center };

    public IndexingCell()
    {
        check.Tone(Tone.Good);
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { check, words } };
    }

    internal void Set(Volume? volume)
    {
        var off = volume?.IndexingOff;
        check.Show(off == true);
        words.Text = off switch { true => "Off", false => "On", _ => "–" };
        words.Tone(off switch { true => Tone.Good, false => Tone.Plain, _ => Tone.Sub });
        words.Spoken(off switch { true => "Indexing off", false => "Indexing on", _ => "No indexing setting" });
    }
}
