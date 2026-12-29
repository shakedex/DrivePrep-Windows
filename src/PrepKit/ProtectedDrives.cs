using System.Collections.Immutable;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrepKit;

public sealed record ProtectedDrive(string Name, string Model, DriveIdentity Identity, ImmutableArray<DriveIdentity> Exceptions)
{
    /// <summary>When a drive can't be told apart from this one, it counts as this one.</summary>
    public bool Covers(Drive drive)
    {
        var match = Identity.Match(DriveIdentity.Of(drive));
        if (match == Match.Same) return !(Identity.Contradicts(DriveIdentity.Of(drive)) && Excepts(drive));
        if (Excepts(drive)) return false;
        return match != Match.Different || (!drive.IsFullyRead && Identity.Size == drive.Size);
    }

    /// <summary>Drives that look like this one but were unprotected manually.</summary>
    public bool Excepts(Drive drive) => Exceptions.Any(e => IsException(e, drive));

    /// <summary>By its volumes, or for a blank drive by its serial. A drive that was only partly read is not taken for a blank one.</summary>
    static bool IsException(DriveIdentity exception, Drive drive)
    {
        if (!exception.Ids.IsEmpty || !drive.Ids.IsEmpty) return exception.Ids.Overlaps(drive.Ids) && !exception.Contradicts(DriveIdentity.Of(drive));
        return drive.IsFullyRead && exception.Match(DriveIdentity.Of(drive)) == Match.SameSerial;
    }

    internal ProtectedDrive AddException(Drive drive)
    {
        if (drive.Ids.IsEmpty && !drive.IsFullyRead) throw new PrepException(PrepError.NotFullyRead);
        if (drive.Ids.IsEmpty && !DriveIdentity.Of(drive).HasSerial) throw new PrepException(PrepError.CannotIdentify);
        return this with { Exceptions = Exceptions.Add(DriveIdentity.Of(drive)) };
    }

    internal ProtectedDrive MoveException(Drive before, Drive after) =>
        this with { Exceptions = [.. Exceptions.Where(e => !IsException(e, before)), DriveIdentity.Of(after)] };
}

/// <summary>
/// The protected drives, one list for the whole computer. It is read from disk before every action.
/// A list that cannot be read protects every drive, and is never overwritten.
/// </summary>
public sealed class ProtectedDrives(string file)
{
    public static ProtectedDrives Standard() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DrivePrep", "protected-drives.json"));

    public string File => file;

    /// <summary>How long a change waits for another program that is changing the list.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Only a file that isn't there counts as an empty list.</summary>
    public ImmutableArray<ProtectedDrive> Load()
    {
        try
        {
            if (SafeFile.Read(file) is not { } text) return [];
            var saved = JsonSerializer.Deserialize<SavedDrive[]>(text, Json) ?? throw new JsonException();
            return [.. saved.Select(d => (d ?? throw new JsonException()).Loaded())];
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new PrepException(PrepError.ListUnreadable, log: e.Message);
        }
    }

    /// <summary>The list as it is now, to check several drives against.</summary>
    public Snapshot Now()
    {
        try { return new Snapshot(Load()); }
        catch (PrepException) { return new Snapshot(null); }
    }

    public sealed class Snapshot
    {
        readonly ImmutableArray<ProtectedDrive>? drives;
        internal Snapshot(ImmutableArray<ProtectedDrive>? drives) => this.drives = drives;

        public bool IsUnreadable => drives is null;
        public bool Covers(Drive drive) => drives is not { } list || list.Any(d => d.Covers(drive));
    }

    public void Protect(Drive drive) => Change(drives =>
    {
        var identity = DriveIdentity.Of(drive);
        if (!identity.HasSerial && identity.Ids.IsEmpty) throw new PrepException(PrepError.CannotIdentify);
        return [.. drives.Where(d => !d.Identity.Equals(identity)), new(drive.MainVolume?.Name ?? "", drive.Model, identity, [])];
    });

    /// <summary>Unprotects this drive. An entry that may belong to another drive stays, with an exception for this one.</summary>
    public void Unprotect(Drive drive) => Change(drives =>
    {
        var kept = ImmutableArray.CreateBuilder<ProtectedDrive>();
        foreach (var entry in drives)
        {
            if (!entry.Covers(drive)) { kept.Add(entry); continue; }
            var match = entry.Identity.Match(DriveIdentity.Of(drive));
            var bothBlank = entry.Identity.Ids.IsEmpty && drive.Ids.IsEmpty && drive.IsFullyRead;
            // A copy of a drive has all its IDs. Unprotecting the copy must not unprotect the original.
            if ((match == Match.Same && !entry.Identity.Contradicts(DriveIdentity.Of(drive))) || (match == Match.SameSerial && bothBlank)) continue;
            kept.Add(entry.AddException(drive));
        }
        return kept.ToImmutable();
    });

    /// <summary>A format gives a drive new IDs. One that was unprotected manually stays unprotected.</summary>
    public void Follow(Drive before, Drive after)
    {
        if (after.Ids.IsEmpty) return;
        Change(drives => [.. drives.Select(d => d.Excepts(before) && !d.Covers(before) ? d.MoveException(before, after) : d)]);
    }

    /// <summary>Reads the list, edits it and writes it back. Two at once, in any program, could lose a drive.</summary>
    void Change(Func<ImmutableArray<ProtectedDrive>, ImmutableArray<ProtectedDrive>> edit)
    {
        try
        {
            MakeFolder();
            using var held = Hold();
            var before = Load();
            var after = edit(before);
            if (after.SequenceEqual(before)) return;
            SafeFile.Replace(file, JsonSerializer.Serialize(after.Select(SavedDrive.Of), Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PrepException(PrepError.Failed, "Can’t change the protected list", e.Message);
        }
    }

    FileStream Hold()
    {
        var until = DateTime.UtcNow + Patience;
        while (true)
        {
            try { return new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && DateTime.UtcNow < until) { Thread.Sleep(20); }
        }
    }

    /// <summary>All users of the computer must be able to change the list, whoever created it.</summary>
    void MakeFolder()
    {
        if (Directory.GetParent(Path.GetFullPath(file)) is not { Exists: false } folder) return;
        folder.Create();
        var security = folder.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        folder.SetAccessControl(security);
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        NumberHandling = JsonNumberHandling.Strict,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    sealed record SavedIdentity(long Size, string? Serial, string[] Ids)
    {
        public static SavedIdentity Of(DriveIdentity identity) =>
            new(identity.Size.Value, identity.Serial, [.. identity.Ids.Order(StringComparer.Ordinal)]);
        public DriveIdentity Loaded() =>
            Ids.Any(id => id is null) ? throw new JsonException() : new DriveIdentity(new(Size), Serial, [.. Ids]);
    }

    sealed record SavedDrive(string Name, string Model, SavedIdentity Identity, SavedIdentity[]? Exceptions = null)
    {
        public static SavedDrive Of(ProtectedDrive drive) => new(drive.Name, drive.Model, SavedIdentity.Of(drive.Identity),
            drive.Exceptions.IsEmpty ? null : [.. drive.Exceptions.Select(SavedIdentity.Of)]);
        public ProtectedDrive Loaded() => new(Name, Model, Identity.Loaded(),
            [.. (Exceptions ?? []).Select(e => (e ?? throw new JsonException()).Loaded())]);
    }
}
