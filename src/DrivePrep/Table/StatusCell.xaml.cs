using Microsoft.UI.Text;

namespace DrivePrep.Table;

/// <summary>What is going on with a drive or a volume, and the button that changes it.</summary>
public sealed partial class StatusCell : UserControl
{
    RowAction action;
    (StatusIcon, Tone)? shownIcon;

    public StatusCell()
    {
        InitializeComponent();
        Stop.Content = Icons.Of("Stop");
        Stop.Hint("Stop");
    }

    public event Action? Mount, RemoveLeftover, Stopped;

    /// <param name="title">The name Narrator says with the buttons.</param>
    public void Set(StatusLine? line, string title, DriveItem? working = null)
    {
        this.Show(line is not null);
        if (line is null) return;
        action = line.Action;

        // On the line of a volume, the button says enough.
        Line.Show(!(action == RowAction.Mount && working is null));
        Words.Text = line.Words;
        Words.Tone(line.Tone);
        Words.FontWeight = line.Tone is Tone.Good or Tone.Warn or Tone.Bad || line.Icon == StatusIcon.Lock ? FontWeights.SemiBold : FontWeights.Normal;
        Detail.Tone(Tone.Sub);
        Detail.Say(line.Detail);
        Line.Hint(line.Hover);
        Icon.Show(line.Icon != StatusIcon.None);
        if (shownIcon != (line.Icon, line.Tone))
        {
            shownIcon = (line.Icon, line.Tone);
            Icon.Tone(line.Tone);
            Icon.Content = line.Icon == StatusIcon.None ? null : Icons.Of(line.Icon.ToString(), line.Icon == StatusIcon.Drive ? 24 : 20);
        }

        var busy = working is { IsWorking: true } ? working : null;
        Left.Say(busy?.TimeLeft);
        Bar.Show(busy is not null && busy.Stage is not Stage.Working { Step.Stage: PrepStage.WaitingForSpeedTest });
        Bar.IsIndeterminate = busy is { Progress: null } && Bar.Visibility == Visibility.Visible;
        Bar.Value = working?.Progress ?? 0;
        Stop.Show(working?.CanStop == true);
        Stop.Spoken($"Stop {title}");

        Action.Show(action != RowAction.None);
        Action.IsEnabled = line.IsActionOn;
        // The shield says that Windows will ask for permission.
        Action.Content = action == RowAction.Mount
            ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icons.Of("Shield", 14), new TextBlock { Text = "Mount" } } }
            : "Remove Test File";
        Action.Spoken(action == RowAction.Mount ? $"Mount {title}" : $"Remove test file from {title}");
        Action.Hint(action == RowAction.RemoveLeftover ? "Left over from a speed test" : null);
    }

    void ActionClicked(object sender, RoutedEventArgs e) => (action == RowAction.Mount ? Mount : RemoveLeftover)?.Invoke();
    void StopClicked(object sender, RoutedEventArgs e) => Stopped?.Invoke();
}
