using System.Text.Json;

namespace PrepKit;

/// <summary>The window's side of the conversation.</summary>
public static class HelperTalk
{
    /// <summary>Sends the orders and passes on the news until each has ended.</summary>
    /// <param name="stayedConnected">Asked right before a drive is erased.</param>
    public static async Task Run(Stream pipe, HelperOrders orders, Func<Drive, bool> stayedConnected, Action<HelperNews> news, CancellationToken stop = default)
    {
        var line = new MessagePipe(pipe);
        await line.Send(orders, stop);
        var open = orders.Orders.ToDictionary(o => o.Drive.Id, o => o.Drive);
        while (open.Count > 0)
        {
            HelperNews? next;
            try { next = await line.Receive<HelperNews>(stop); }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { throw new PrepException(PrepError.Failed, log: $"The helper stopped: {e.Message}"); }
            if (next is null) throw new PrepException(PrepError.Failed, log: "The helper stopped");
            if (!open.TryGetValue(next.DriveId, out var drive)) continue;
            if (next.AsksConnected) await line.Send(new HelperAnswer(drive.Id, stayedConnected(drive)), stop);
            else
            {
                if (next.IsEnd) open.Remove(next.DriveId);
                news(next);
            }
        }
    }
}
