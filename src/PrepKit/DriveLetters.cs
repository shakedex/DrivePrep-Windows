using Microsoft.Win32;
using Windows.Win32;

namespace PrepKit;

/// <summary>The letters a drive may get, as the user sees them: their network drives count as taken.</summary>
public static class DriveLetters
{
    /// <summary>Its own ones first, so a formatted drive keeps its letter.</summary>
    public static string For(Drive drive) => For(drive, PInvoke.GetLogicalDrives(), NetworkLetters());

    /// <param name="taken">One bit for each letter from A.</param>
    /// <param name="network">Letters of network drives, also those that aren't connected right now.</param>
    internal static string For(Drive drive, uint taken, IEnumerable<char> network)
    {
        var own = drive.Volumes.OrderByDescending(v => v.Size).Select(v => v.Letter).OfType<char>().Where(l => l is >= 'D' and <= 'Z').ToList();
        var reserved = network.Select(char.ToUpperInvariant).ToHashSet();
        var free = Enumerable.Range('D', 'Z' - 'D' + 1).Select(l => (char)l).Where(l => (taken & (1u << (l - 'A'))) == 0 && !reserved.Contains(l));
        return string.Concat(own.Concat(free).Distinct());
    }

    static IEnumerable<char> NetworkLetters()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey("Network");
            return [.. (key?.GetSubKeyNames() ?? []).Where(n => n.Length == 1).Select(n => n[0])];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }
}
