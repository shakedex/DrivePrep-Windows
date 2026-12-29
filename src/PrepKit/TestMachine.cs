using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.Win32;

namespace PrepKit;

public sealed record MachineFacts(string? MarkJson, string? MachineId, bool IsHostedRunner);

/// <summary>
/// Decides whether this computer may run tests and development builds. Only a virtual machine that was marked by
/// `scripts/mark-test-computer.ps1`, or a GitHub-hosted runner, may. Anything unclear is a no.
/// </summary>
public static class TestMachine
{
    static string MarkFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DrivePrep-Test", "mark.json");

    public static MachineFacts Read() => new(ReadMark(), ReadMachineId(),
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
        && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted");

    /// <summary>Null when tests may run here.</summary>
    public static string? Refusal(MachineFacts facts) =>
        facts.IsHostedRunner || Mark(facts) is not null ? null : "This computer isn’t marked for testing DrivePrep. Nothing was run.";

    /// <summary>Serials of the drives that tests on real drives may erase. Any other drive is off limits.</summary>
    public static ImmutableHashSet<string> ErasableSerials(MachineFacts facts) =>
        facts.IsHostedRunner ? [] : Mark(facts) ?? [];

    /// <summary>Whether a virtual disk counts as an external drive. Never in a released app.</summary>
    internal static bool AllowsVirtualDisks { get; } =
#if DEBUG
        Refusal(Read()) is null;
#else
        false;
#endif

    /// <summary>Ends the program unless it may run here.</summary>
    public static void Require(Action<string>? show = null)
    {
        if (Refusal(Read()) is not { } refusal) return;
        (show ?? Console.Error.WriteLine)(refusal);
        Environment.Exit(3);
    }

    /// <summary>The serials in a mark made for this very Windows installation, or null.</summary>
    static ImmutableHashSet<string>? Mark(MachineFacts facts)
    {
        if (string.IsNullOrEmpty(facts.MachineId) || facts.MarkJson is null) return null;
        try
        {
            using var json = JsonDocument.Parse(facts.MarkJson);
            if (json.RootElement.GetProperty("machine").GetString() != facts.MachineId) return null;
            var serials = json.RootElement.GetProperty("erasable").EnumerateArray().Select(e => e.GetString()).ToList();
            return serials.Any(string.IsNullOrWhiteSpace) ? null : [.. serials.OfType<string>()];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    static string? ReadMark()
    {
        try { return File.ReadAllText(MarkFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string? ReadMachineId()
    {
        try { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }
}
