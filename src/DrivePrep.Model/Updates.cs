namespace DrivePrep;

/// <summary>When to look for a new version. Looking and installing is WinSparkle's work.</summary>
public static class Updates
{
    static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>An update opens the real app, so the demo gets none. Neither does a build that is not a release.</summary>
    public static bool IsOffered(string version, bool isDemo) => version != "0.0.0" && !isDemo;

    /// <summary>Once a day, and never while a drive is busy.</summary>
    public static bool IsDue(DateTimeOffset? last, DateTimeOffset now, bool isBusy) =>
        !isBusy && (last is not { } before || now - before >= Day || before > now);   // the clock was set back
}
