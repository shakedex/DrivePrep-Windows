namespace DrivePrep;

public sealed partial class DriveList
{
    /// <summary>In GB.</summary>
    public static ImmutableArray<int> TestSizes => [5, 20, 100];

    /// <summary>Speed tests run one at a time so they don't slow each other down.</summary>
    readonly SemaphoreSlim testLine = new(1, 1);

    /// <summary>A job ended: what to say, and whether it went well. Never raised in the demo.</summary>
    public event Action<string, bool>? Announced;

    void Announce(string words, bool good)
    {
        if (!IsDemo) Announced?.Invoke(words, good);
    }

    // Jobs that need Windows' permission

    /// <summary>Erases drives. Only the red button in the format dialog calls this.</summary>
    public Task Format(IReadOnlyList<(DriveItem Item, string Name)> orders)
    {
        if (Recipe.AddsFolders && FolderProblem is not null) return Task.CompletedTask;
        var folders = Recipe.AddsFolders ? FolderPaths : [];
        return Run([.. orders
            .Select(o => (o.Item, Name: o.Name.Trim()))
            .Where(o => Drives.Contains(o.Item) && o.Item.CanFormat && Names.Problem(o.Name, Recipe.Format) is null)
            .DistinctBy(o => o.Item)
            .Select(o => (o.Item, new PrepOptions(Recipe.Format, o.Name, Recipe.IndexingOff && Recipe.Format == DiskFormat.Ntfs, folders)))],
            Ready);
    }

    /// <summary>Only NTFS has the setting.</summary>
    public IReadOnlyList<DriveItem> Indexable => [.. Usable.Where(d => d.FormatWords == DiskFormat.Ntfs.Label())];

    public Task IndexingOff() => Run([.. Indexable.Select(d => (d, new PrepOptions(null, null, true, [])))], "Indexing off");

    public Task AddFolders()
    {
        var folders = FolderPaths;
        if (folders.IsEmpty || FolderProblem is not null) return Task.CompletedTask;
        return Run([.. Usable.Select(d => (d, new PrepOptions(null, null, false, folders)))], "Folders added");
    }

    /// <summary>One order for all of them, so Windows asks once.</summary>
    async Task Run(IReadOnlyList<(DriveItem Item, PrepOptions Options)> work, string done)
    {
        if (work.Count == 0) return;
        // The drives as the user saw them when they clicked.
        var jobs = work.ToDictionary(w => w.Item.Drive.Id, w => new Job(w.Item, w.Options, w.Item.Drive, w.Item.Stage, w.Item.Trouble));
        foreach (var (item, _) in work)
        {
            item.Trouble = null;
            item.Stage = new Stage.Working(new(PrepStage.Checking));
        }
        foreach (var (item, options) in work)
        {
            if (item.Renaming is { } renaming) await renaming;
            if (options.Format is not null) item.Draft = options.Name;
        }

        var ending = new List<Task>();
        Exception? broken = null;
        try
        {
            await foreach (var next in backend.Prepare([.. jobs.Values.Select(j => new PrepOrder(j.Before, j.Options))]))
            {
                if (!jobs.TryGetValue(next.DriveId, out var job) || job.HasEnded) continue;
                // So the next format doesn't take it along.
                if (job.Options.Format is not null && next.End is not Outcome.Declined && selected.Remove(job.Item.Key)) Changed();
                if (next.Step is { } step)
                {
                    job.HasBegun |= step.Stage != PrepStage.Checking;
                    job.Item.Advance(step, DateTime.UtcNow);
                }
                if (next.End is not { } end) continue;
                job.HasEnded = true;
                ending.Add(End(job, end, done));
            }
        }
        catch (Exception e) { broken = e; }
        // A missing answer counts as a failure.
        foreach (var job in jobs.Values.Where(j => !j.HasEnded))
        {
            var error = job.HasBegun && job.Options.Format is not null ? PrepError.NotFinished : PrepError.Failed;
            ending.Add(End(job, new Outcome.Failed(new PrepException(error, broken?.Message ?? "", (broken as PrepException)?.Log ?? "")), done));
        }
        await Task.WhenAll(ending);
    }

    async Task End(Job job, Outcome end, string done)
    {
        var item = job.Item;
        var isFormat = job.Options.Format is not null;
        await Look();   // while it still counts as working: a format changes every ID on it
        item.Draft = null;
        switch (end)
        {
            case Outcome.Declined:
                item.Trouble = job.Trouble;
                item.Stage = job.Stage;
                return;
            case Outcome.Done(var result):
                if (isFormat) item.Speed = null;
                item.Stage = new Stage.Done(done, result.Warnings);
                Note(JobWords(job.Options), item, done, job.Before, result.Warnings);
                await Look();
                Announce(isFormat ? $"{item.Title} is ready" : $"{item.Title}: {done}", true);
                return;
            case Outcome.Failed(var error):
                var title = error.Error == PrepError.NotFinished ? "Not finished" : isFormat ? "Couldn’t erase" : "Didn’t work";
                item.Trouble = Trouble.From(title, error);
                item.Stage = Stage.Rest;
                Note(JobWords(job.Options), item, null, job.Before);
                await Look();
                Announce($"{item.Title}: {title}", false);
                return;
        }
    }

    static string JobWords(PrepOptions options) =>
        options.Format is { } format ? $"Format, {format.Label()}" : options.IndexingOff ? "Indexing Off" : "Folders";

    sealed record Job(DriveItem Item, PrepOptions Options, Drive Before, Stage Stage, Trouble? Trouble)
    {
        /// <summary>Past the checks, so something on the drive may have changed.</summary>
        public bool HasBegun { get; set; }
        public bool HasEnded { get; set; }
    }

    public async Task Rename(DriveItem item, string typed)
    {
        var name = typed.Trim();
        if (!Drives.Contains(item) || !item.IsUsable || name.Length == 0 || name == item.VolumeName) return;
        item.Trouble = null;
        DiskFormat? format = item.FormatWords == DiskFormat.ExFat.Label() ? DiskFormat.ExFat
            : item.FormatWords == DiskFormat.Ntfs.Label() ? DiskFormat.Ntfs : null;
        if (Names.Problem(name, format) is { } problem) { item.Trouble = new Trouble(problem); return; }

        var (drive, previous, mine) = (item.Drive, item.Renaming, new TaskCompletionSource());
        item.Draft = name;
        item.Renaming = mine.Task;
        if (previous is not null) await previous;
        Trouble? trouble = null;
        var declined = false;
        try
        {
            Outcome? end = null;
            await foreach (var next in backend.Prepare([new(drive, new(null, name, false, []))])) end = next.End ?? end;
            declined = end is Outcome.Declined;
            if (end is null) trouble = new Trouble("Couldn’t rename");
            if (end is Outcome.Failed(var error)) trouble = Trouble.From("Couldn’t rename", error);
        }
        catch (Exception e) { trouble = Trouble.From("Couldn’t rename", e); }
        await Look();
        if (trouble is not null) item.Trouble = trouble;
        var isLast = item.Renaming == mine.Task;   // no newer name is waiting
        if (isLast) item.Draft = null;
        if (!declined) Note("Rename", item, "Renamed", drive, trouble: trouble);
        if (isLast)
        {
            item.Renaming = null;
        }
        mine.SetResult();
    }

    /// <summary>One volume, or everything on the drives that isn't mounted.</summary>
    public async Task Mount(IReadOnlyList<DriveItem> items, VolumeId? volume = null)
    {
        var waiting = items.Where(d => Drives.Contains(d) && d.CanMount).Distinct().ToDictionary(d => d.Drive.Id, d => (Item: d, d.Trouble));
        if (waiting.Count == 0) return;
        foreach (var (item, _) in waiting.Values)
        {
            item.Trouble = null;
            item.MountingVolume = volume;
            item.IsMounting = true;
        }
        var ends = new Dictionary<string, Outcome>();
        Exception? broken = null;
        try
        {
            await foreach (var next in backend.Mount([.. waiting.Values.Select(w => new MountOrder(w.Item.Drive, volume))]))
                if (next.End is { } end) ends[next.DriveId] = end;
        }
        catch (Exception e) { broken = e; }
        await Look();
        foreach (var (id, (item, trouble)) in waiting)
        {
            item.Trouble = ends.GetValueOrDefault(id) switch
            {
                Outcome.Done => null,
                Outcome.Declined => trouble,
                Outcome.Failed(var error) => Trouble.From("Couldn’t mount", error),
                _ => broken is null ? new Trouble("Couldn’t mount") : Trouble.From("Couldn’t mount", broken),
            };
            if (ends.GetValueOrDefault(id) is not Outcome.Declined) Note("Mount", item, "Mounted");
            item.MountingVolume = null;
            item.IsMounting = false;
        }
    }

    // Jobs that don't

    /// <summary>Windows ejects a device with every drive on it, so all of them have to be free and selected.</summary>
    public Task Eject(IReadOnlyList<DriveItem> items)
    {
        var wanted = items.Where(d => Drives.Contains(d) && d.CanLeave).ToHashSet();
        var devices = Drives.GroupBy(d => d.Drive.DeviceGroup ?? d.Drive.Id).Where(g => g.Any(wanted.Contains)).Select(g => g.ToList()).ToList();
        return Task.WhenAll(devices.Select(async drives =>
        {
            if (drives.FirstOrDefault(d => !wanted.Contains(d)) is { } other)
            {
                foreach (var item in drives.Where(wanted.Contains))
                {
                    item.Trouble = new Trouble("Couldn’t eject", $"Shared with {other.Title}");
                    Note("Eject", item, null);
                }
                return;
            }
            foreach (var item in drives) { item.Trouble = null; item.IsEjecting = true; }
            foreach (var item in drives) if (item.Renaming is { } renaming) await renaming;
            Trouble? trouble = null;
            try { await backend.Eject([.. drives.Select(d => d.Drive)]); }
            catch (Exception e) { trouble = Trouble.From("Couldn’t eject", e); }
            await Look();
            foreach (var item in drives)
            {
                item.Trouble = trouble;
                Note("Eject", item, "Ejected");
                item.IsEjecting = false;
            }
        }));
    }

    public Task TestSpeed(int gigabytes) => Task.WhenAll(Usable.Select(d => TestSpeed(d, gigabytes * Bytes.GB)));

    async Task TestSpeed(DriveItem item, Bytes size)
    {
        var before = item.Stage;
        using var stopper = item.Stopper = new CancellationTokenSource();
        item.Trouble = null;
        item.Speed = null;
        item.Trace = new SpeedTrace(size);
        item.Stage = new Stage.Working(new(PrepStage.WaitingForSpeedTest));
        if (item.Renaming is { } renaming) await renaming;

        var here = SynchronizationContext.Current;
        void Report(PrepStep step)
        {
            var now = DateTime.UtcNow;
            if (here is null) item.Advance(step, now); else here.Post(_ => item.Advance(step, now), null);
        }
        Trouble? trouble = null;
        try
        {
            await testLine.WaitAsync(stopper.Token);
            try
            {
                stopper.Token.ThrowIfCancellationRequested();   // its turn can come at the very moment it is stopped
                item.Speed = await backend.SpeedTest(item.Drive, size, Report, stopper.Token);
            }
            finally { testLine.Release(); }
        }
        catch (OperationCanceledException) when (stopper.IsCancellationRequested) { }   // stopped on purpose; nothing to say
        catch (Exception e) { trouble = Trouble.From("Speed test failed", e); }
        await Look();   // the test file is gone again
        item.Stopper = null;
        item.Trace = null;
        item.Trouble = trouble;
        item.Stage = before;
        Note($"Speed Test, {size.Value / Bytes.GB.Value} GB", item, item.Speed is null ? null : "Done", speed: item.Speed);
        await Look();   // and the drive may be too, now that nothing holds its line
        if (item.Speed is { } speed) Announce($"{item.Title} writes at {(long)Math.Round(speed.WriteMBps)} MB/s", true);
        else if (trouble is not null) Announce($"{item.Title}: {trouble.Title}", false);
    }

    public void Stop(DriveItem item)
    {
        if (item.CanStop) item.Stopper?.Cancel();
    }

    /// <summary>The file an interrupted test left behind. Only the button next to it calls this.</summary>
    public async Task RemoveLeftover(DriveItem item)
    {
        if (!Drives.Contains(item) || !item.CanFormat || item.LeftoverBytes is null) return;
        item.Trouble = null;
        item.IsRemovingLeftover = true;
        Trouble? trouble = null;
        try { await backend.RemoveLeftover(item.Drive); }
        catch (Exception e) { trouble = Trouble.From("Couldn’t remove", e); }
        await Look();
        item.Trouble = trouble;
        Note("Remove Test File", item, "Removed");
        item.IsRemovingLeftover = false;
    }

    // Activity

    /// <summary>Notes how a job ended. Called the moment it did, while the trouble is still about this job. No result: stopped.</summary>
    void Note(string job, DriveItem item, string? done, Drive? before = null, ImmutableArray<string>? warnings = null,
        SpeedResult? speed = null, Trouble? trouble = null)
    {
        trouble ??= item.Trouble;
        var warned = warnings ?? [];
        var slowed = speed?.Slowdown?.ToMBps;
        var names = string.Join(", ", (before?.Volumes ?? []).Select(v => v.Name).Where(n => n.Length > 0));
        Activity.Add(new Activity(
            Guid.NewGuid(), DateTimeOffset.Now,
            Drive: item.Name.Length == 0 ? "No name" : item.Name,
            Was: names.Length == 0 || names == item.Name ? null : names,
            item.Drive.Model, item.Drive.Size, item.Drive.Link?.Serial, job,
            Result: trouble?.Title ?? warned.FirstOrDefault() ?? (slowed is { } pace ? $"Slowed to {Math.Round(pace)} MB/s" : done ?? "Stopped"),
            Outcome: trouble is not null ? ActivityOutcome.Bad : !warned.IsEmpty || slowed is not null ? ActivityOutcome.Warning
                : done is null ? ActivityOutcome.Stopped : ActivityOutcome.Good,
            Reason: trouble is { Detail.Length: > 0 } ? trouble.Detail : warned.Length > 1 ? string.Join(", ", warned.Skip(1)) : null,
            Report: trouble is not null || !warned.IsEmpty ? item.Report(AppInfo.Version, AppInfo.WindowsVersion) : null,
            speed?.WriteMBps, speed?.ReadMBps, slowed));
    }

    // Quitting

    /// <summary>Something is happening that quitting would cut short.</summary>
    public bool IsUnfinished => Drives.Any(d => d.IsUnfinished);
    /// <summary>The PC must not go to sleep in the middle.</summary>
    public bool KeepsAwake => Drives.Any(d => d.IsWorking);

    /// <summary>Stops the speed tests, lets everything else finish, and returns when every drive is at rest.</summary>
    public async Task WindDown()
    {
        if (savingFolders is not null) SaveFolders();
        while (IsUnfinished)
        {
            foreach (var item in Drives.ToList()) Stop(item);
            await Task.Delay(50);
        }
    }

    /// <summary>The errors on the selected drives, ready to paste.</summary>
    public string? Reports
    {
        get
        {
            var all = Targets.Select(d => d.Report(AppInfo.Version, AppInfo.WindowsVersion)).OfType<string>().ToList();
            return all.Count == 0 ? null : string.Join("\n\n", all);
        }
    }
}
