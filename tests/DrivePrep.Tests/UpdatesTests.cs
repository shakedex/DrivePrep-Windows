namespace DrivePrep.Tests;

public class UpdatesTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OnlyAReleasedAppLooksForUpdates()
    {
        Assert.True(Updates.IsOffered("2026.12.0", isDemo: false));
        Assert.False(Updates.IsOffered("2026.12.0", isDemo: true));
        Assert.False(Updates.IsOffered("0.0.0", isDemo: false));
    }

    [Fact]
    public void ItLooksOnceADay()
    {
        Assert.True(Updates.IsDue(null, Now, isBusy: false));
        Assert.False(Updates.IsDue(Now.AddHours(-23), Now, isBusy: false));
        Assert.True(Updates.IsDue(Now.AddHours(-24), Now, isBusy: false));
        Assert.True(Updates.IsDue(Now.AddDays(3), Now, isBusy: false));
    }

    [Fact]
    public void ItNeverLooksWhileADriveIsBusy() => Assert.False(Updates.IsDue(null, Now, isBusy: true));
}
