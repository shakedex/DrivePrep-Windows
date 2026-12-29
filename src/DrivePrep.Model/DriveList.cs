using System.Collections.ObjectModel;

namespace DrivePrep;

/// <summary>The drives connected right now, and which are selected. Used from one thread only.</summary>
public sealed partial class DriveList : Observable
{
    public const string Ready = "Ready";

    readonly IBackend backend;
    readonly Storage storage;
    readonly HashSet<Guid> selected = [];
    Dictionary<VolumeId, VolumeGlance> seen = [];
    Dictionary<string, Medium> seenMedia = [];
    Task? currentLook;
    Recipe recipe;
    CancellationTokenSource? savingFolders;

    public DriveList(IBackend backend, Storage storage, bool isDemo)
    {
        (this.backend, this.storage, IsDemo) = (backend, storage, isDemo);
        recipe = storage.LoadRecipe();
        Folders = Folder.Parse(storage.Folders.Load());
        FoldersCannotBeSaved = storage.Folders.IsUnreadable;
    }

    public bool IsDemo { get; }
    public ActivityLog Activity => storage.Activity;
    public ObservableCollection<DriveItem> Drives { get; } = [];
    /// <summary>The drives the toolbar acts on. Only the user selects a drive, never the app.</summary>
    public IReadOnlySet<Guid> Selected => selected;
    /// <summary>The first answer is in. Before that, "No drives" would only be a guess.</summary>
    public bool HasLooked { get; private set; }
    public bool CannotRead { get; private set; }
    /// <summary>The list of protected drives is there but can't be read, so every drive counts as protected.</summary>
    public bool ProtectedUnreadable { get; private set; }
    public string ProtectedFile => backend.Protected.File;

    // Which drives are here

    /// <summary>Keeps the list up to date until <paramref name="stop"/>.</summary>
    public async Task Watch(CancellationToken stop)
    {
        var here = SynchronizationContext.Current;
        CancellationTokenSource? soon = null;
        void LookSoon() => here?.Post(async _ =>
        {
            soon?.Cancel();
            var mine = soon = CancellationTokenSource.CreateLinkedTokenSource(stop);
            // Plugging in sets off a burst of events.
            try { await Task.Delay(400, mine.Token); } catch (OperationCanceledException) { return; }
            await Look();
        }, null);

        backend.DrivesChanged += LookSoon;
        try
        {
            await Look();
            while (true)
            {
                await Task.Delay(IsDemo ? 1000 : 3000, stop);
                await (IsDemo ? Look() : LookIfFilesMoved());   // simulated drives raise no events
            }
        }
        catch (OperationCanceledException) { }
        finally { backend.DrivesChanged -= LookSoon; }
    }

    /// <summary>Looks again. One at a time and in order, so an old answer never lands on top of a new one.</summary>
    public Task Look() => currentLook = LookAfter(currentLook);

    async Task LookAfter(Task? previous)
    {
        if (previous is not null) try { await previous; } catch (Exception) { }   // already reported to its caller
        // From before the reading, so a file or card that lands in between is noticed next time.
        var before = await Glance([.. Drives.Select(d => d.Drive)]);
        seenMedia = await Media();
        IReadOnlyList<Drive>? found;
        try { found = await backend.Drives(); } catch (Exception) { found = null; }
        seen = await Glance(found ?? []);
        foreach (var (id, glance) in before) seen[id] = glance;
        CannotRead = found is null;
        HasLooked = true;

        var rest = (found ?? []).ToList();
        foreach (var item in Drives.ToList())
        {
            var index = rest.FindIndex(item.IsSame);
            if (index >= 0)
            {
                item.Drive = rest[index];
                rest.RemoveAt(index);
            }
            // Mid-erase a drive can drop out of the list for a moment. It is still being worked on.
            else if (item.IsWorking) rest.RemoveAll(d => d.Id == item.Drive.Id);
            else
            {
                item.PropertyChanged -= ItemChanged;
                selected.Remove(item.Key);
                Drives.Remove(item);
            }
        }
        foreach (var drive in rest)
        {
            var item = new DriveItem(drive);
            item.PropertyChanged += ItemChanged;
            Drives.Add(item);
        }
        MarkProtected();
        MarkTwins();
        // Ready means ready for footage: empty, and all of it was seen to be.
        foreach (var item in Drives)
            if (!item.Drive.IsEmpty && item.Stage is Stage.Done { What: Ready }) item.Stage = Stage.Rest;
        Changed();
    }

    async Task<Dictionary<VolumeId, VolumeGlance>> Glance(IReadOnlyList<Drive> drives)
    {
        try { return new(await backend.Glance(drives)); } catch (Exception) { return []; }
    }

    async Task<Dictionary<string, Medium>> Media()
    {
        try { return new(await backend.Media(), StringComparer.OrdinalIgnoreCase); } catch (Exception) { return []; }
    }

    /// <summary>
    /// Windows says nothing when a card is put into a reader, while files are copied, or when a letter or name is changed in Explorer or a drive is unlocked.
    /// </summary>
    public async Task LookIfFilesMoved()
    {
        if (Drives.Any(d => d.Drive.State == DriveState.NotResponding) || await MediaChanged()) { await Look(); return; }
        // A speed test fills the drive by itself.
        var resting = Drives.Where(d => !d.IsBusy).Select(d => d.Drive).ToList();
        if ((await Glance(resting)).Any(now => seen.TryGetValue(now.Key, out var before) && Differs(before, now.Value))) await Look();
    }

    async Task<bool> MediaChanged()
    {
        var busy = Drives.Where(d => d.IsBusy).Select(d => d.Drive.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (await Media()).Any(now => !busy.Contains(now.Key) && now.Value != seenMedia.GetValueOrDefault(now.Key));
    }

    static bool Differs(VolumeGlance before, VolumeGlance now) =>
        now.Letter != before.Letter || now.Name != before.Name || now.Free is null != before.Free is null
        || now.Free is { } free && before.Free is { } was && Math.Abs((free - was).Value) > 10 * Bytes.MB.Value;

    void ItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Changed();

    /// <summary>Two of the same model and size are told apart by the end of the serial number, as short as possible.</summary>
    void MarkTwins()
    {
        foreach (var item in Drives)
        {
            var serials = Drives.Where(d => d.Drive.Model == item.Drive.Model && d.Drive.Size == item.Drive.Size)
                .Select(d => d.Drive.Link?.Serial ?? "").ToList();
            var own = item.Drive.Link?.Serial ?? "";
            item.SerialMark = serials.Count < 2 || own.Length == 0 ? null
                : Enumerable.Range(4, Math.Max(1, own.Length - 3)).Select(n => own[^Math.Min(n, own.Length)..])
                    .FirstOrDefault(end => serials.Count(s => s.EndsWith(end, StringComparison.Ordinal)) == 1);
        }
    }

    // Selecting

    public void Select(DriveItem item, bool on)
    {
        if (on && Drives.Contains(item) ? selected.Add(item.Key) : selected.Remove(item.Key)) Changed();
    }

    public void SelectOnly(IEnumerable<DriveItem> items)
    {
        var keys = items.Where(Drives.Contains).Select(d => d.Key).ToHashSet();
        if (selected.SetEquals(keys)) return;
        selected.Clear();
        selected.UnionWith(keys);
        Changed();
    }

    /// <summary>Every drive the app may work on.</summary>
    public void SelectAll(bool on) => SelectOnly(on ? Drives.Where(d => !d.IsProtected) : []);

    /// <summary>The selected drives, top to bottom.</summary>
    public IReadOnlyList<DriveItem> Targets => [.. Drives.Where(d => selected.Contains(d.Key))];
    /// <summary>Not protected and not already doing something. Every action starts from these.</summary>
    public IReadOnlyList<DriveItem> Free => [.. Targets.Where(d => d.CanFormat)];
    /// <summary>Those whose volume can be worked on without formatting.</summary>
    public IReadOnlyList<DriveItem> Usable => [.. Targets.Where(d => d.IsUsable)];
    public IReadOnlyList<DriveItem> Mountable => [.. Targets.Where(d => d.CanMount)];
    public IReadOnlyList<DriveItem> Ejectable => [.. Targets.Where(d => d.CanLeave)];
    public IReadOnlyList<DriveItem> Protectable => Ejectable;
    /// <summary>The one selected drive, when it is protected and can be unprotected.</summary>
    public DriveItem? Unlockable => !ProtectedUnreadable && Targets is [{ IsProtected: true } only] ? only : null;

    /// <summary>"7 drives", "2 of 7 selected"</summary>
    public string Subtitle => Drives.Count == 0 ? ""
        : selected.Count > 0 ? $"{selected.Count} of {Drives.Count} selected"
        : Drives.Count == 1 ? "1 drive" : $"{Drives.Count} drives";

    // Protected drives

    void MarkProtected()
    {
        var now = backend.Protected.Now();
        ProtectedUnreadable = now.IsUnreadable;
        foreach (var item in Drives) item.IsProtected = now.Covers(item.Drive);
    }

    /// <summary>From here on the app does nothing at all to the selected drives.</summary>
    public void Protect()
    {
        foreach (var item in Protectable)
        {
            item.Trouble = null;
            try
            {
                backend.Protected.Protect(item.Drive);
                selected.Remove(item.Key);
            }
            catch (PrepException e) { item.Trouble = Trouble.From("Couldn’t protect", e); }
            Note("Protect", item, "Protected");
        }
        MarkProtected();
        Changed();
    }

    public void Unprotect(DriveItem item)
    {
        item.Trouble = null;
        try { backend.Protected.Unprotect(item.Drive); }
        catch (PrepException e) { item.Trouble = Trouble.From("Still protected", e); }
        Note("Unprotect", item, "Unprotected");
        MarkProtected();
        Changed();
    }

    // Remembering

    public Recipe Recipe
    {
        get => recipe;
        set
        {
            if (value == recipe) return;
            recipe = value;
            storage.SaveRecipe(value);
            Changed();
        }
    }

    public ObservableCollection<Folder> Folders { get; }
    public bool FoldersCannotBeSaved { get; private set; }
    public ImmutableArray<string> FolderPaths => FolderTree.Paths(Folder.Text(Folders));
    /// <summary>Why Windows can't make these folders, or null when it can.</summary>
    public string? FolderProblem =>
        FolderPaths.SelectMany(p => p.Split('\\')).Select(Names.FolderProblem).FirstOrDefault(p => p is not null);

    /// <summary>For the folder editor, after every change. Waits until the typing stops.</summary>
    public async void SaveFoldersSoon()
    {
        Changed();
        savingFolders?.Cancel();
        var mine = savingFolders = new CancellationTokenSource();
        try { await Task.Delay(600, mine.Token); } catch (OperationCanceledException) { return; }
        SaveFolders();
    }

    public void SaveFolders()
    {
        savingFolders?.Cancel();
        savingFolders = null;
        try { storage.Folders.Save(Folder.Text(Folders)); FoldersCannotBeSaved = false; }
        catch (Exception e) when (e is PrepException or IOException or UnauthorizedAccessException) { FoldersCannotBeSaved = true; }
        Changed();
    }
}
