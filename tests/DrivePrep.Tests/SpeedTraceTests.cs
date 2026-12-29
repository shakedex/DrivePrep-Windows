using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

public class SpeedTraceTests
{
    static readonly DateTime Start = new(2026, 1, 1);

    [Fact]
    public void TheSpeedShownIsAnAverageOfTheLastSteps()
    {
        var trace = new SpeedTrace(new(10 * GB));
        trace.Add(0, Start, reading: false);
        Assert.Null(trace.Now);
        trace.Add(0.1, Start.AddSeconds(1), reading: false);        // 1 GB in a second
        Assert.Equal(1000, trace.Now ?? 0, 3);
        trace.Add(0.11, Start.AddSeconds(1.2), reading: false);     // too soon to change what is shown
        Assert.Equal(1000, trace.Now ?? 0, 3);
        trace.Add(0.2, Start.AddSeconds(3), reading: false);
        Assert.Equal(2 * 1000 / 3.0, trace.Now ?? 0, 3);
        for (var n = 1; n <= 5; n++) trace.Add(0.2 + n * 0.05, Start.AddSeconds(3 + n), reading: false);
        Assert.Equal(500, trace.Now ?? 0, 3);                      // the fast start has left the average
    }

    [Fact]
    public void ReadingStartsAfresh()
    {
        var trace = new SpeedTrace(new(10 * GB));
        trace.Add(0, Start, reading: false);
        trace.Add(1, Start.AddSeconds(10), reading: false);
        trace.Add(0, Start.AddSeconds(11), reading: true);
        Assert.True(trace.IsReading);
        Assert.Null(trace.Now);
        Assert.Null(trace.SecondsLeft);
    }

    [Fact]
    public void TimeLeftAppearsAfterThreePercent()
    {
        var trace = new SpeedTrace(new(10 * GB));
        trace.Add(0, Start, reading: false);
        trace.Add(0.03, Start.AddSeconds(3), reading: false);
        Assert.Null(trace.SecondsLeft);
        trace.Add(0.1, Start.AddSeconds(10), reading: false);
        Assert.Equal(90, trace.SecondsLeft ?? 0, 3);
    }

    [Fact]
    public void ATestFillsTheBarOnceForBothPasses()
    {
        var item = Item(Volume());
        item.Trace = new SpeedTrace(new(5 * GB));
        item.Stage = new Stage.Working(new(PrepStage.WaitingForSpeedTest));
        Assert.True(item.CanStop);
        item.Advance(new(PrepStage.Checking), Start);   // the test's own start, while the drive may still wait its turn
        Assert.Equal("Waiting", item.StatusWords);
        item.Advance(new(PrepStage.Writing, 0.5), Start);
        Assert.Equal(0.25, item.Progress);
        item.Advance(new(PrepStage.Reading, 0.5), Start);
        Assert.Equal(0.75, item.Progress);
        item.Stage = Stage.Rest;
        item.Advance(new(PrepStage.Reading, 0.6), Start);   // a late one
        Assert.Equal(Stage.Rest, item.Stage);
    }

    [Fact]
    public void AnEraseCannotBeStopped()
    {
        var item = Item(Volume());
        item.Stage = new Stage.Working(new(PrepStage.Erasing));
        Assert.False(item.CanStop);
        Assert.Null(item.Progress);
    }
}
