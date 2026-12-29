using System.Collections.Concurrent;

namespace PrepKit.Tests;

/// <summary>In a temporary folder. The size is small, so the speeds mean nothing.</summary>
public sealed class SpeedTestTests : IDisposable
{
    readonly TemporaryFolder temporary = new();
    string Folder => temporary.Path;
    public void Dispose() => temporary.Dispose();

    const int MiB = 1 << 20;
    string Root => Folder + @"\";
    string TestFile => Path.Combine(Folder, SpeedTest.FileName);

    [Fact]
    public void ItMeasuresAndLeavesNothingBehind()
    {
        var steps = new List<PrepStep>();
        var result = SpeedTest.Run(Root, new(40 * MiB), steps.Add, TestContext.Current.CancellationToken);
        Assert.True(result.WriteMBps > 0);
        Assert.True(result.ReadMBps > 0);
        Assert.Equal(5, result.WriteSamples.Length);   // one for each block, as a hundredth is smaller than a block
        Assert.Equal(new Bytes(8 * MiB), result.SampleBytes);
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
        Assert.Equal([PrepStage.Writing, PrepStage.Reading], steps.Select(s => s.Stage).Distinct());
        Assert.Equal(1, steps.Last().Fraction);
        Assert.Equal(steps.Count, steps.Distinct().Count());
    }

    [Fact]
    public void TheSizeIsRoundedDownToWholeBlocks()
    {
        var steps = new List<PrepStep>();
        Assert.Equal(2, SpeedTest.Run(Root, new(20 * MiB), steps.Add, TestContext.Current.CancellationToken).WriteSamples.Length);
    }

    [Fact]
    public void TheFileIsWhereItShouldBeWhileItRuns()
    {
        Bytes? seen = null;
        SpeedTest.Run(Root, new(16 * MiB), s => { if (s.Stage == PrepStage.Reading) seen ??= SpeedTest.Leftover(Root); }, TestContext.Current.CancellationToken);
        Assert.Equal(new Bytes(16 * MiB), seen);
    }

    [Theory]
    [InlineData(PrepStage.Writing)]
    [InlineData(PrepStage.Reading)]
    public void StoppingRemovesTheFile(PrepStage at)
    {
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => SpeedTest.Run(Root, new(40 * MiB), s => { if (s.Stage == at) stop.Cancel(); }, stop.Token));
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
    }

    [Fact]
    public void ADriveThatIsTooFullIsRefusedBeforeAnythingIsWritten()
    {
        var error = Assert.Throws<PrepException>(() => SpeedTest.Run(Root, new(long.MaxValue / 2), _ => Assert.Fail("started"), TestContext.Current.CancellationToken));
        Assert.Equal(PrepError.NotEnoughSpace, error.Error);
        Assert.Empty(Directory.GetFileSystemEntries(Folder));
    }

    [Fact]
    public void OnlyAPlainFileWithExactlyOurNameIsALeftover()
    {
        Assert.Null(SpeedTest.Leftover(Root));
        File.WriteAllText(TestFile + ".txt", "someone's");
        Assert.Null(SpeedTest.Leftover(Root));
        Directory.CreateDirectory(TestFile);
        Assert.Null(SpeedTest.Leftover(Root));
        SpeedTest.RemoveLeftover(Root);
        Assert.True(Directory.Exists(TestFile));
        Directory.Delete(TestFile);
        File.WriteAllText(TestFile, "12345");
        Assert.Equal(new Bytes(5), SpeedTest.Leftover(Root));
    }

    [Fact]
    public void RemovingALeftoverTakesNothingElse()
    {
        File.WriteAllText(TestFile, "old");
        File.WriteAllText(Path.Combine(Folder, "A001.mov"), "footage");
        SpeedTest.RemoveLeftover(Root);
        Assert.Equal(["A001.mov"], Directory.GetFileSystemEntries(Folder).Select(Path.GetFileName));
    }

    [Fact]
    public void NoOtherProgramMayWriteToItMeanwhile()
    {
        var errors = new ConcurrentBag<Exception>();
        SpeedTest.Run(Root, new(16 * MiB), _ => { try { File.OpenWrite(TestFile).Dispose(); } catch (Exception e) { errors.Add(e); } }, TestContext.Current.CancellationToken);
        Assert.All(errors, e => Assert.IsAssignableFrom<IOException>(e));
        Assert.NotEmpty(errors);
    }
}
