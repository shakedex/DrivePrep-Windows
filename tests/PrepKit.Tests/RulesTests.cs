using System.Text.RegularExpressions;

namespace PrepKit.Tests;

/// <summary>Enforces the code conventions the compiler can't check. See DEVELOPMENT.md.</summary>
public partial class RulesTests
{
    static readonly string[] Folders = ["src", "tests", "checks"];

    static void AssertNowhere(Regex pattern, params string[] kinds)
    {
        var files = Folders.SelectMany(f => SweepTests.Files(f, kinds)).Concat(Directory.EnumerateFiles(SweepTests.Repo(), "*.props"))
            .Where(f => kinds.Contains(Path.GetExtension(f)) && Path.GetFileName(f) != "RulesTests.cs").ToList();
        Assert.NotEmpty(files);
        var found = files.SelectMany(f => File.ReadLines(f).Select((line, n) => (line, n)).Where(l => pattern.IsMatch(l.line)).Select(l => $"{Path.GetFileName(f)}:{l.n + 1} {l.line.Trim()}"));
        Assert.Empty(found);
    }

    [Fact]
    public void NoErrorIsSilenced()
    {
        AssertNowhere(Silenced, ".cs");
        AssertNowhere(TurnedOff, ".csproj", ".props");
    }

    [Fact]
    public void AMissingValueIsNeverWavedThrough()
    {
        // So the pattern itself is known to work.
        foreach (var bad in new[] { "x!.Y", "x = null!;", "Get()!)", "a[0]![1]", "\"text\"!,", "x!" }) Assert.Matches(Waved, bad);
        foreach (var good in new[] { "x != y", "!x", "if (!(a))", "(!x)", "a && !b", "\"Done!\"" }) Assert.DoesNotMatch(Waved, good);
        AssertNowhere(Waved, ".cs");
    }

    /// <summary>Another account can put a link where the list is. With administrator rights that would write anywhere.</summary>
    [Fact]
    public void TheHelperOnlyReadsTheProtectedList()
    {
        var files = SweepTests.Files(Path.Combine("src", "PrepKit.Disk"), ".cs").Concat(SweepTests.Files(Path.Combine("src", "DrivePrep.Helper"), ".cs")).ToList();
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, f => ListChange.IsMatch(File.ReadAllText(f)));
    }

    /// <summary>Otherwise a setting of the user's account loads any code into the helper, which has administrator rights.</summary>
    [Fact]
    public void NothingIsLoadedIntoTheHelper() =>
        Assert.Contains("<StartupHookSupport>false</StartupHookSupport>", File.ReadAllText(Path.Combine(SweepTests.Repo(), "src", "DrivePrep.Helper", "DrivePrep.Helper.csproj")));

    [Fact]
    public void XamlIsBoundWhenItIsBuilt() => AssertNowhere(OldBinding, ".xaml");

    [Fact]
    public void CallsToWindowsAreGenerated()
    {
        Assert.Matches(ByHand, "[LibraryImport(\"kernel32\")]");
        AssertNowhere(ByHand, ".cs");
    }

    [GeneratedRegex(@"#pragma\s+warning|SuppressMessage|#nullable\s+disable")] private static partial Regex Silenced { get; }
    [GeneratedRegex("NoWarn|WarningsNotAsErrors|<Nullable>(?!enable)")] private static partial Regex TurnedOff { get; }
    [GeneratedRegex(@"[\w)\]>""]!(?![=""])")] private static partial Regex Waved { get; }
    [GeneratedRegex(@"\.(Follow|Protect|Unprotect)\(")] private static partial Regex ListChange { get; }
    [GeneratedRegex(@"\{Binding\b|<Binding\b")] private static partial Regex OldBinding { get; }
    [GeneratedRegex(@"\[\s*(DllImport|LibraryImport)(?!\(File, EntryPoint = ""win_sparkle_)")] private static partial Regex ByHand { get; }
}
