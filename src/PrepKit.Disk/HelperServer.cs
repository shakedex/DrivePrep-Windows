using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using System.Threading.Channels;

namespace PrepKit;

/// <summary>
/// The helper's side of the conversation: takes the requests of one action, does them side by side and tells how each ended.
/// When the window disappears it finishes the drives it has begun, and begins no others.
/// </summary>
sealed class HelperServer(IDisks disks, ProtectedDrives protectedDrives, string version)
{
    /// <summary>For the window's answer. No answer counts as no.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan Pause { get; init; } = TimeSpan.FromMilliseconds(500);

    readonly Channel<HelperNews> news = Channel.CreateUnbounded<HelperNews>();
    readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> questions = new();
    readonly CancellationTokenSource gone = new();

    public async Task Serve(Stream pipe)
    {
        var line = new MessagePipe(pipe);
        if (await line.Receive<HelperOrders>() is not { } orders) return;
        var sending = Send(line);
        var listening = Listen(line);
        var refusal = orders.Version != version ? $"The window is version {orders.Version}, the helper {version}"
            : orders.Orders.DistinctBy(o => o.Drive.Id, StringComparer.OrdinalIgnoreCase).Count() != orders.Orders.Length ? "Two orders for one drive" : null;
        await Task.WhenAll(orders.Orders.Select(o => Task.Factory.StartNew(() =>
        {
            HelperNews end;
            try { end = refusal is null ? new(o.Drive.Id, Done: Do(o)) : throw new PrepException(PrepError.Refused, log: refusal); }
            catch (Exception e) { end = new(o.Drive.Id, Failed: HelperFailure.Of(e)); }
            news.Writer.TryWrite(end);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        news.Writer.Complete();
        await sending;
        await Task.WhenAny(listening, Task.Delay(Patience));   // until the window has read it all and hangs up
    }

    PrepResult Do(HelperOrder order)
    {
        var id = order.Drive.Id;
        var prepper = new Prepper(disks, protectedDrives) { Pause = Pause, StayedConnected = () => StayedConnected(id) };
        switch (order)
        {
            case HelperOrder.Prepare(var drive, var options, var letters):
                return prepper.Prepare(drive, options, [.. letters], step => news.Writer.TryWrite(new(id, step)));
            case HelperOrder.Mount(var drive, var volume, var letters):
                prepper.Mount(drive, volume, [.. letters]);
                return new("", []);
            case HelperOrder.EjectCard(var drive):
                prepper.EjectCard(drive);
                return new("", []);
            default: throw new PrepException(PrepError.Refused);
        }
    }

    bool StayedConnected(string id)
    {
        var answer = questions.GetOrAdd(id, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
        news.Writer.TryWrite(new(id, AsksConnected: true));
        try { return answer.Task.WaitAsync(Patience, gone.Token).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { return false; }
    }

    async Task Send(MessagePipe line)
    {
        await foreach (var next in news.Reader.ReadAllAsync())
        {
            if (gone.IsCancellationRequested) continue;
            try { await line.Send(next); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { gone.Cancel(); }
        }
    }

    async Task Listen(MessagePipe line)
    {
        try
        {
            while (await line.Receive<HelperAnswer>() is { } answer)
                questions.GetOrAdd(answer.DriveId, _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(answer.StayedConnected);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or ObjectDisposedException or InvalidOperationException) { }
        gone.Cancel();
    }
}
