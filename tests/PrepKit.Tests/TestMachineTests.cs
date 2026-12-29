namespace PrepKit.Tests;

public class TestMachineTests
{
    const string Mark = """{"machine":"A-1","erasable":["S1","S2"]}""";

    [Fact] public void AMarkedComputerMayRun() => Assert.Null(TestMachine.Refusal(new(Mark, "A-1", false)));
    [Fact] public void AHostedRunnerMayRun() => Assert.Null(TestMachine.Refusal(new(null, "X", true)));
    [Fact] public void AnUnmarkedComputerMayNot() => Assert.NotNull(TestMachine.Refusal(new(null, "A-1", false)));
    [Fact] public void ACopiedMarkDoesNotCount() => Assert.NotNull(TestMachine.Refusal(new(Mark, "B-2", false)));
    [Fact] public void WithoutAMachineIdNothingRuns() => Assert.NotNull(TestMachine.Refusal(new(Mark, null, false)));

    [Theory]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"machine":7,"erasable":[]}""")]
    [InlineData("""{"machine":"A-1"}""")]
    [InlineData("""{"machine":"A-1","erasable":[null]}""")]
    public void ADamagedMarkDoesNotCount(string mark)
    {
        Assert.NotNull(TestMachine.Refusal(new(mark, "A-1", false)));
        Assert.Empty(TestMachine.ErasableSerials(new(mark, "A-1", false)));
    }

    [Fact] public void OnlyListedSerialsMayBeErased() =>
        Assert.Equal(["S1", "S2"], TestMachine.ErasableSerials(new(Mark, "A-1", false)).Order());
    [Fact] public void ACopiedMarkListsNoSerials() => Assert.Empty(TestMachine.ErasableSerials(new(Mark, "B-2", false)));
    [Fact] public void AHostedRunnerListsNoSerials() => Assert.Empty(TestMachine.ErasableSerials(new(Mark, "A-1", true)));
}
