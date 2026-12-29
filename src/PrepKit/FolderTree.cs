using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PrepKit;

/// <summary>
/// A folder tree written as indented lines:
/// <code>
/// Footage
///   A_Cam
///   B_Cam
/// Audio
/// </code>
/// </summary>
public static class FolderTree
{
    const string NotInNames = "<>:\"/\\|?*";

    /// <summary>Paths for every folder, parents first.</summary>
    public static ImmutableArray<string> Paths(string text)
    {
        var open = new Stack<(int Indent, string Path)>();
        var paths = new List<string>();
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var expanded = line.Replace("\t", "  ");
            var name = Usable(expanded.Trim());
            if (name is "" or "." or "..") continue;
            var indent = expanded.TakeWhile(c => c == ' ').Count();
            while (open.TryPeek(out var last) && last.Indent >= indent) open.Pop();
            var path = open.TryPeek(out var parent) ? $@"{parent.Path}\{name}" : name;
            open.Push((indent, path));
            if (!paths.Contains(path)) paths.Add(path);
        }
        return [.. paths];
    }

    static string Usable(string name) => string.Concat(name.Select(c => NotInNames.Contains(c) || char.IsControl(c) ? '-' : c));

    /// <summary>
    /// Creates the folders inside <paramref name="root"/>. Existing folders are left as they are. Every path is checked
    /// before the first one is made. The root may be a volume path, in which Windows doesn't resolve "..".
    /// </summary>
    public static void Create(IEnumerable<string> paths, string root)
    {
        var all = paths.ToList();
        Check(all);
        foreach (var path in all) Directory.CreateDirectory(Path.Combine(root, path));
    }

    /// <summary>Fails when Windows can't make one of them, or one would be outside the drive.</summary>
    public static void Check(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (path.Split('\\').Any(name => name is "" or "." or ".." || name != Usable(name)))
                throw new PrepException(PrepError.Refused, "A folder is outside the drive");
            if (path.Split('\\').Select(Names.FolderProblem).FirstOrDefault(p => p is not null) is { } problem)
                throw new PrepException(PrepError.BadName, problem);
        }
    }
}

/// <summary>
/// The saved folders, as the text of a <see cref="FolderTree"/>. A file that exists but cannot be read is never
/// overwritten. Without a file, as in the demo, nothing is saved.
/// </summary>
public sealed class TemplateStore(string? file)
{
    const string Starter = "Footage\nAudio\nReports";

    /// <summary>The per-user data folder.</summary>
    public static string StandardFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DrivePrep");
    public static string StandardFile => Path.Combine(StandardFolder, "folder-templates.json");

    public bool IsUnreadable { get; private set; }

    public string Load()
    {
        IsUnreadable = false;
        if (file is null) return Starter;
        try
        {
            if (SafeFile.Read(file) is not { } text) return Starter;
            return JsonSerializer.Deserialize<Saved>(text, Json)?.Folders ?? throw new JsonException();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            IsUnreadable = true;
            return "";
        }
    }

    public void Save(string text)
    {
        if (file is null) return;
        Load();
        if (IsUnreadable) throw new PrepException(PrepError.Refused, "Can’t read your saved folders");
        SafeFile.MakeFolderFor(file);
        SafeFile.Replace(file, JsonSerializer.Serialize(new Saved(text), Json));
    }

    sealed record Saved(string Folders);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
