using PrepKit;
using Xunit.Runner.Common;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestPipelineStartup(typeof(Startup))]

/// <summary>
/// Runs before any test is found. On a computer that isn't marked for testing the program ends here, so no test runs at all.
/// It ends the program because `dotnet test` waits forever for one that only reports an error.
/// </summary>
public sealed class Startup : ITestPipelineStartup
{
    public ValueTask StartAsync(IMessageSink diagnosticMessageSink)
    {
        TestMachine.Require();
        return ValueTask.CompletedTask;
    }

    public ValueTask StopAsync() => ValueTask.CompletedTask;
}
