using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrepKit;

/// <summary>A number of bytes. Its own type, so it can't be mistaken for a position, a speed or a disk number.</summary>
[JsonConverter(typeof(BytesAsNumber))]
public readonly record struct Bytes(long Value) : IComparable<Bytes>
{
    public static readonly Bytes Zero = new(0);
    public static readonly Bytes MB = new(1_000_000);
    public static readonly Bytes GB = new(1_000_000_000);
    public static readonly Bytes TB = new(1_000_000_000_000);

    public static Bytes operator +(Bytes a, Bytes b) => new(checked(a.Value + b.Value));
    public static Bytes operator -(Bytes a, Bytes b) => new(checked(a.Value - b.Value));
    public static Bytes operator *(long times, Bytes a) => new(checked(times * a.Value));
    public static Bytes operator /(Bytes a, long parts) => new(a.Value / parts);
    /// <summary>How many times <paramref name="b"/> goes into <paramref name="a"/>.</summary>
    public static double operator /(Bytes a, Bytes b) => (double)a.Value / b.Value;
    public static bool operator <(Bytes a, Bytes b) => a.Value < b.Value;
    public static bool operator >(Bytes a, Bytes b) => a.Value > b.Value;
    public static bool operator <=(Bytes a, Bytes b) => a.Value <= b.Value;
    public static bool operator >=(Bytes a, Bytes b) => a.Value >= b.Value;
    public int CompareTo(Bytes other) => Value.CompareTo(other.Value);

    /// <summary>The plain number: it is part of saved drive IDs. For display, use <see cref="ByteText"/>.</summary>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

public static class BytesSum
{
    public static Bytes Sum<T>(this IEnumerable<T> items, Func<T, Bytes> of) => items.Aggregate(Bytes.Zero, (sum, item) => sum + of(item));
}

/// <summary>Saved as the plain number it always was.</summary>
sealed class BytesAsNumber : JsonConverter<Bytes>
{
    public override Bytes Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => new(reader.GetInt64());
    public override void Write(Utf8JsonWriter writer, Bytes value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
}

/// <summary>Windows' number for a disk. Another disk can get it once this one is unplugged.</summary>
public readonly record struct DiskNumber(uint Value)
{
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Windows' name for a volume, like \\?\Volume{...}, or a synthetic one for a partition Windows can't read.</summary>
public readonly record struct VolumeId(string Value)
{
    /// <summary>The top folder of the volume, which works without a drive letter too.</summary>
    public string Root => Value + @"\";
    public override string ToString() => Value;
}
