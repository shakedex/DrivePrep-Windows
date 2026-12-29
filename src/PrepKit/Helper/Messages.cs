using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrepKit;

/// <summary>What the window may ask of the helper. There is nothing else, and no way to skip a check.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(Prepare), "prepare")]
[JsonDerivedType(typeof(Mount), "mount")]
[JsonDerivedType(typeof(EjectCard), "eject-card")]
public abstract record HelperOrder(Drive Drive)
{
    /// <param name="Letters">Free for the user, the wanted ones first. The helper can't see their network drives.</param>
    public sealed record Prepare(Drive Drive, PrepOptions Options, string Letters) : HelperOrder(Drive);
    /// <param name="Volume">Or every one without a letter.</param>
    public sealed record Mount(Drive Drive, VolumeId? Volume, string Letters) : HelperOrder(Drive);
    /// <summary>The one order that needs no administrator.</summary>
    public sealed record EjectCard(Drive Drive) : HelperOrder(Drive);
}

/// <summary>Everything one action started. Sent once, first.</summary>
public sealed record HelperOrders(string Version, ImmutableArray<HelperOrder> Orders);

/// <summary>Whether a drive stayed plugged in since the user clicked. Only the window can know.</summary>
public sealed record HelperAnswer(string DriveId, bool StayedConnected);

public sealed record HelperFailure(PrepError Error, string Message, string Log)
{
    public static HelperFailure Of(Exception e) => e is PrepException known ? new(known.Error, known.Message, known.Log) : new(PrepError.Failed, new PrepException(PrepError.Failed).Message, e.ToString());
    public PrepException Exception => new(Error, Message, Log);
}

/// <summary>A step on one drive, the question whether it stayed connected, or how its order ended.</summary>
public sealed record HelperNews(string DriveId, PrepStep? Step = null, bool AsksConnected = false, PrepResult? Done = null, HelperFailure? Failed = null)
{
    [JsonIgnore] public bool IsEnd => Done is not null || Failed is not null;
}

/// <summary>Messages over a pipe, each with its length in front.</summary>
public sealed class MessagePipe(Stream stream)
{
    const int Most = 4 << 20;
    readonly SemaphoreSlim writing = new(1, 1);

    static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    public async Task Send<T>(T message, CancellationToken stop = default)
    {
        var words = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        var all = new byte[4 + words.Length];
        BitConverter.TryWriteBytes(all, words.Length);
        words.CopyTo(all, 4);
        await writing.WaitAsync(stop);
        try { await stream.WriteAsync(all, stop); await stream.FlushAsync(stop); }
        finally { writing.Release(); }
    }

    /// <summary>Null when the other side is gone.</summary>
    public async Task<T?> Receive<T>(CancellationToken stop = default) where T : class
    {
        var head = new byte[4];
        if (await stream.ReadAtLeastAsync(head, 4, throwOnEndOfStream: false, stop) < 4) return null;
        var length = BitConverter.ToInt32(head);
        if (length is <= 0 or > Most) throw new InvalidDataException($"A message of {length} bytes");
        var words = new byte[length];
        await stream.ReadExactlyAsync(words, stop);
        return JsonSerializer.Deserialize<T>(words, Json) ?? throw new InvalidDataException("An empty message");
    }
}
