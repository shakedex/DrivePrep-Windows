namespace DrivePrep;

public sealed partial class ActivityRow : UserControl
{
    public static readonly DependencyProperty EntryProperty = DependencyProperty.Register(
        nameof(Entry), typeof(object), typeof(ActivityRow), new PropertyMetadata(null, (row, _) => ((ActivityRow)row).Refresh()));

    public ActivityRow() => InitializeComponent();

    /// <summary>An <see cref="Activity"/>.</summary>
    public object? Entry { get => GetValue(EntryProperty); set => SetValue(EntryProperty, value); }

    void Refresh()
    {
        if (Entry is not Activity entry) return;
        var at = entry.Date.LocalDateTime;
        When.Text = $"{at:d MMM}, {at:t}";
        When.Hint($"{at:F}");
        Drive.Text = entry.Drive;
        DriveWords.Text = entry.DriveWords;
        Names.Hint(entry.Serial is { Length: > 0 } serial ? $"Serial {serial}" : null);
        Job.Text = entry.Job;
        Result.Text = entry.Result;
        Reason.Say(entry.Reason);
        Outcome.Hint(entry.Reason);
        var (icon, tone) = entry.Outcome switch
        {
            ActivityOutcome.Good => ("Good", Tone.Good),
            ActivityOutcome.Warning => ("Warn", Tone.Warn),
            ActivityOutcome.Bad => ("Bad", Tone.Bad),
            _ => ("Stop", Tone.Sub),
        };
        Icon.Tone(tone);
        Icon.Content = Icons.Of(icon);
        Write.Text = entry.WriteMBps is { } write ? $"{Math.Round(write)}" : "";
        Read.Text = entry.ReadMBps is { } read ? $"{Math.Round(read)}" : "";
    }
}
