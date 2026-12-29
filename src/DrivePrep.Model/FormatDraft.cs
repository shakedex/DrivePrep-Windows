using System.Collections.ObjectModel;
using System.ComponentModel;

namespace DrivePrep;

/// <summary>One drive in the format dialog.</summary>
public sealed class FormatRow(DriveItem item, FormatDraft draft) : Observable
{
    string newName = item.Name;

    public DriveItem Item { get; } = item;
    public string NewName { get => newName; set => Set(ref newName, value); }

    public string OldNames => Item.Drive.Volumes.Select(v => v == Item.Volume ? Item.Name : v.Name).Where(n => n.Length > 0).ToList() is { Count: > 0 } names
        ? string.Join(", ", names) : "No name";
    public string Model => $"{Item.ModelWords}, {ByteText.For(Item.Drive.Size)}";
    public string? Problem => Names.Problem(NewName.Trim(), draft.Format);

    /// <summary>What the erase takes with it.</summary>
    public string Contents => Item.Drive switch
    {
        { HasFiles: true } drive => ByteText.For(drive.UsedBytes) + (drive.HasUnread ? " + unread" : ""),
        { IsEmpty: true } => "Empty",
        { HoldsNoVolumes: true } => "No volumes",
        _ => "Unread",
    };
    public bool IsLoss => !Item.Drive.IsEmpty && !Item.Drive.HoldsNoVolumes;

    internal void Refresh() => Changed();
}

/// <summary>Everything the format dialog knows: the selected drives with their new names, and how to format them.</summary>
public sealed class FormatDraft : Observable, IDisposable
{
    readonly DriveList list;

    public FormatDraft(DriveList list)
    {
        this.list = list;
        Rows = [.. list.Free.Select(d => new FormatRow(d, this))];
        foreach (var row in Rows) row.PropertyChanged += RowChanged;
        list.PropertyChanged += ListChanged;
    }

    public void Dispose() => list.PropertyChanged -= ListChanged;

    public ObservableCollection<FormatRow> Rows { get; }
    /// <summary>The drives were read again since this opened, so what it says about them is from now.</summary>
    public bool IsFresh { get; private set; }

    public async Task Refresh()
    {
        await list.Look();
        IsFresh = !list.CannotRead;
        Changed();
    }

    public DiskFormat Format
    {
        get => list.Recipe.Format;
        set { list.Recipe = list.Recipe with { Format = value }; foreach (var row in Rows) row.Refresh(); }
    }
    public bool CanTurnIndexingOff => Format == DiskFormat.Ntfs;
    public bool IndexingOff { get => CanTurnIndexingOff && list.Recipe.IndexingOff; set => list.Recipe = list.Recipe with { IndexingOff = value }; }
    public bool AddsFolders { get => list.Recipe.AddsFolders; set => list.Recipe = list.Recipe with { AddsFolders = value }; }

    public string Title => Rows.Count == 1 ? "Format" : $"Format {Rows.Count} Drives";
    public string EraseLabel => Rows.Count == 1 ? $"Erase {Rows[0].Item.EraseTitle}" : $"Erase {Rows.Count} Drives";
    public bool CanErase => IsFresh && Rows.Count > 0 && Rows.All(r => r.Problem is null) && !(AddsFolders && list.FolderProblem is not null);
    /// <summary>The last drive was unplugged.</summary>
    public bool ShouldClose => Rows.Count == 0;

    public bool CanNumber => Rows.Count > 1 && Rows[0].NewName.Trim().Length > 0;
    public void Number()
    {
        foreach (var (row, name) in Rows.Zip(Names.Numbered(Rows[0].NewName, Rows.Count))) row.NewName = name;
    }

    /// <summary>Erases the drives. Only the red button calls this.</summary>
    public Task Erase() => CanErase ? list.Format([.. Rows.Select(r => (r.Item, r.NewName))]) : Task.CompletedTask;

    void RowChanged(object? sender, PropertyChangedEventArgs e) => Changed();

    /// <summary>A drive that was unplugged, or got busy or protected, drops off.</summary>
    void ListChanged(object? sender, PropertyChangedEventArgs e)
    {
        foreach (var row in Rows.ToList())
            if (list.Drives.Contains(row.Item) && row.Item.CanFormat) row.Refresh(); else Rows.Remove(row);
        Changed();
    }
}
