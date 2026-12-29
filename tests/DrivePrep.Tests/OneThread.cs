using System.Collections.Concurrent;

namespace DrivePrep.Tests;

/// <summary>Runs a test on one thread, as the window does. Fails when it takes too long.</summary>
static class OneThread
{
    public static void Run(Func<Task> test)
    {
        var before = SynchronizationContext.Current;
        using var queue = new BlockingCollection<(SendOrPostCallback Work, object? State)>();
        SynchronizationContext.SetSynchronizationContext(new Context(queue));
        try
        {
            var task = test();
            task.ContinueWith(_ => queue.Add((_ => { }, null)), TaskScheduler.Default);
            var until = DateTime.UtcNow.AddSeconds(20);
            while (!task.IsCompleted)
            {
                if (!queue.TryTake(out var next, until - DateTime.UtcNow is { Ticks: > 0 } left ? left : TimeSpan.Zero))
                    throw new TimeoutException("The test didn't end.");
                next.Work(next.State);
            }
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    sealed class Context(BlockingCollection<(SendOrPostCallback, object?)> queue) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            try { queue.Add((d, state)); }
            catch (ObjectDisposedException) { }   // the test is over
        }
        public override SynchronizationContext CreateCopy() => this;
    }
}
