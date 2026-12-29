using System.Collections.ObjectModel;

namespace DrivePrep;

/// <summary>One folder in the tree that gets added to a drive.</summary>
public sealed class Folder(string name) : Observable
{
    string name = name;
    public string Name { get => name; set => Set(ref name, value); }
    public ObservableCollection<Folder> Children { get; init; } = [];

    /// <summary>Reads the saved form: one folder per line, two spaces deeper for each level.</summary>
    public static ObservableCollection<Folder> Parse(string text)
    {
        var lines = new Queue<(int Depth, string Name)>(text.ReplaceLineEndings("\n").Split('\n')
            .Select(l => (l.TakeWhile(c => c == ' ').Count(), l.Trim())).Where(l => l.Item2.Length > 0));

        ObservableCollection<Folder> Read(int limit)
        {
            var folders = new ObservableCollection<Folder>();
            while (lines.TryPeek(out var line) && line.Depth > limit)
            {
                lines.Dequeue();
                folders.Add(new Folder(line.Name) { Children = Read(line.Depth) });
            }
            return folders;
        }
        return Read(-1);
    }

    /// <summary>Folders without a name yet are left out, along with anything inside them.</summary>
    public static string Text(IEnumerable<Folder> folders) => string.Join('\n', Lines(folders, 0));

    static IEnumerable<string> Lines(IEnumerable<Folder> folders, int depth) => folders
        .Where(f => f.Name.Trim().Length > 0)
        .SelectMany(f => Lines(f.Children, depth + 1).Prepend(new string(' ', depth * 2) + f.Name.Trim()));
}
