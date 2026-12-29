using System.Globalization;

namespace PrepKit;

public static class ByteText
{
    static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB"];

    /// <summary>"2 TB", "812 GB", "4 MB": decimal, as drives are sold.</summary>
    public static string For(Bytes bytes)
    {
        var value = bytes.Value / 1000.0;
        var unit = 0;
        while (value >= 999.5 && unit < Units.Length - 1) { value /= 1000; unit++; }
        var text = value < 9.95 ? value.ToString("0.#", CultureInfo.InvariantCulture) : value.ToString("0", CultureInfo.InvariantCulture);
        return $"{text} {Units[unit]}";
    }
}
