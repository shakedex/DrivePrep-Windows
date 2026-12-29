using System.Collections.Immutable;
using System.Globalization;

namespace PrepKit;

public static class Names
{
    /// <summary>Why this volume name cannot be used, or null when it can.</summary>
    public static string? Problem(string name, DiskFormat? format)
    {
        if (name.Length == 0) return "Needs a name";
        if (name[0] == '.') return "Can’t start with a dot";
        if (name.Any(char.IsControl)) return "Has a character that can’t be used";
        if (name.AsSpan().ContainsAny('/', ':')) return "Can’t use / or :";
        // Counted as Windows does: an emoji takes two.
        if (format == DiskFormat.ExFat && name.Length > 11) return "11 characters max";
        if (name.Length > 32) return "32 characters max";
        return name.AsSpan().ContainsAny("\"*<>?\\|") ? "Can’t use \" * < > ? \\ |" : null;
    }

    /// <summary>PROD_01 gives PROD_01, PROD_02, ... A name without a number gets one.</summary>
    public static ImmutableArray<string> Numbered(string first, int count)
    {
        var name = first.Trim();
        var stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        var digits = name[stem.Length..];
        long start = 1;
        if (digits.Length == 0) stem += "_";
        else if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out start) || start > long.MaxValue - count)
            return [.. Enumerable.Repeat(name, count)];
        var width = digits.Length == 0 ? 2 : digits.Length;
        return [.. Enumerable.Range(0, count).Select(n => stem + (start + n).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0'))];
    }

    static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            .. "123456789¹²³".SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })];

    /// <summary>Why Windows cannot make a folder with this name, or null when it can.</summary>
    public static string? FolderProblem(string name)
    {
        if (name.EndsWith('.')) return "Can’t end with a dot";
        var stem = name.Split('.')[0].Trim();
        return Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase) ? "Reserved by Windows" : null;
    }
}
