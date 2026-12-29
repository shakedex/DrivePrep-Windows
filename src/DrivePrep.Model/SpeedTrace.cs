namespace DrivePrep;

/// <summary>A speed test as it happens.</summary>
public sealed class SpeedTrace(Bytes size)
{
    readonly List<(double Fraction, DateTime Time)> marks = [];
    DateTime nowChanged;

    public bool IsReading { get; private set; }
    /// <summary>The speed to show, in MB/s. Changes a few times a second, slowly enough to read.</summary>
    public double? Now { get; private set; }
    /// <summary>Of the whole write pass, once it is over.</summary>
    public double? WriteAverage { get; private set; }

    public void Add(double fraction, DateTime time, bool reading)
    {
        if (reading != IsReading)
        {
            if (reading && marks.Count > 1 && (marks[^1].Time - marks[0].Time).TotalSeconds is > 0 and var took)
                WriteAverage = (marks[^1].Fraction - marks[0].Fraction) * (size / Bytes.MB) / took;
            IsReading = reading;
            marks.Clear();
            Now = null;
        }
        if (marks.Count > 0 && fraction <= marks[^1].Fraction) return;
        marks.Add((fraction, time));
        if (marks.Count < 2) return;
        // Averaged over the last few steps, so the number can be read.
        var from = marks[Math.Max(0, marks.Count - 5)];
        var seconds = (time - from.Time).TotalSeconds;
        if (seconds <= 0 || (Now is not null && (time - nowChanged).TotalSeconds <= 0.4)) return;
        Now = (fraction - from.Fraction) * (size / Bytes.MB) / seconds;
        nowChanged = time;
    }

    /// <summary>Time left in this pass.</summary>
    public double? SecondsLeft
    {
        get
        {
            if (marks.Count == 0) return null;
            var (first, last) = (marks[0], marks[^1]);
            var done = last.Fraction - first.Fraction;
            return done > 0.03 ? (last.Time - first.Time).TotalSeconds / done * (1 - last.Fraction) : null;
        }
    }
}
