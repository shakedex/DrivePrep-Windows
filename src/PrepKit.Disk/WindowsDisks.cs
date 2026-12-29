using System.Collections.Immutable;
using System.ComponentModel;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>The real disks, through Windows' storage management.</summary>
sealed class WindowsDisks : IDisks
{
    public Drive? Read(string id) => DriveReader.Read(id);
    public IDisk Open(string id) => new WindowsDisk(id);
}

sealed class WindowsDisk : IDisk
{
    readonly SafeFileHandle handle;   // goes dead for good when the disk is unplugged
    readonly RawDevice device;
    readonly DiskNumber number;
    readonly ManagementScope storage = new(@"\\.\root\Microsoft\Windows\Storage");

    public WindowsDisk(string id)
    {
        if (!RawReader.DiskPaths().Contains(id, StringComparer.OrdinalIgnoreCase)) throw new PrepException(PrepError.DriveChanged, log: "Windows lists no such disk");
        try { handle = Native.Open(id); }
        catch (Win32Exception e) { throw new PrepException(PrepError.DriveChanged, log: e.Message); }
        device = RawReader.ReadDevice(id, handle);
        // Its own check, whatever the reader said.
        if (!DriveReader.IsListed(device, RawReader.WindowsDisks()) || device.Number is not { } known) { handle.Dispose(); throw new PrepException(PrepError.Refused); }
        number = known;
    }

    public void Dispose() => handle.Dispose();

    public void StillThere()
    {
        var (now, card, size) = (RawReader.Number(handle), RawReader.MediaChanges(handle), RawReader.Size(handle));
        if (now != number || size != device.Size || card != device.MediaChanges)
            throw new PrepException(PrepError.DriveChanged, log: $"Disk {number} no longer answers, or as disk {now} of {size} bytes, change {card} instead of {device.MediaChanges}");
    }

    public RawDisk Layout() => RawReader.Layout(handle) ?? throw new PrepException(PrepError.NotFullyRead, log: "No answer about the partitions");

    /// <summary>A build that wasn't released may only erase a virtual disk or a drive listed on the test computer.</summary>
    void MayErase()
    {
        StillThere();
#if DEBUG
        if (device.Bus != STORAGE_BUS_TYPE.BusTypeFileBackedVirtual && !TestMachine.ErasableSerials(TestMachine.Read()).Contains(device.Serial))
            throw new PrepException(PrepError.Refused, "Not a test drive");
#endif
    }

    // Volumes

    IEnumerable<(VolumeId Id, long Offset)> Volumes() => RawReader.VolumeIds()
        .SelectMany(id => (RawReader.Extents(id) ?? []).Where(e => e.Disk == number).Select(e => (id, e.Offset)));

    /// <summary>The volume must be on this disk and nowhere else.</summary>
    string Mine(VolumeId volume)
    {
        StillThere();
        if (RawReader.Extents(volume) is not [var only] || only.Disk != number) throw new PrepException(PrepError.DriveChanged, log: $"{volume} is not on this disk");
        return volume.Root;
    }

    public void EjectCard()
    {
        using var locks = Lock(out _);
        if (locks.Handles is not [var first, ..]) throw new PrepException(PrepError.Failed, log: "The card has no volume to eject it by");
        StillThere();
        foreach (var volume in locks.Handles)
            if (Native.Ask(volume, PInvoke.FSCTL_DISMOUNT_VOLUME) is not WIN32_ERROR.NO_ERROR and var kept) throw Failure("Couldn’t eject the card", new Win32Exception((int)kept));
        if (Native.Ask(first, PInvoke.IOCTL_STORAGE_EJECT_MEDIA) is not WIN32_ERROR.NO_ERROR and var error) throw Failure("Couldn’t eject the card", new Win32Exception((int)error));
    }

    public IDisposable LockVolumes(out bool waited) => Lock(out waited);

    Locks Lock(out bool waited)
    {
        waited = false;
        var locks = new Locks();
        try
        {
            foreach (var volume in Volumes().Select(v => v.Id).Distinct().ToList())
                for (var until = DateTime.UtcNow.AddSeconds(5); ;)
                {
                    WIN32_ERROR error;
                    try
                    {
                        var open = Native.Open(volume.Value, GENERIC_ACCESS_RIGHTS.GENERIC_READ | GENERIC_ACCESS_RIGHTS.GENERIC_WRITE);
                        error = Native.Ask(open, PInvoke.FSCTL_LOCK_VOLUME);
                        if (error == WIN32_ERROR.NO_ERROR) { locks.Handles.Add(open); break; }
                        open.Dispose();
                    }
                    catch (Win32Exception e) { error = (WIN32_ERROR)e.NativeErrorCode; }
                    if (DateTime.UtcNow > until) throw new PrepException(PrepError.InUse, log: $"Locking {volume}: {new Win32Exception((int)error).Message}");
                    waited = true;
                    Thread.Sleep(250);
                }
            return locks;
        }
        catch { locks.Dispose(); throw; }
    }

    sealed class Locks : IDisposable
    {
        public List<SafeFileHandle> Handles { get; } = [];
        public void Dispose() { foreach (var handle in Handles) handle.Dispose(); }
    }

    // Partitions

    public void Clear() { MayErase(); Call(Disk(), "Clear", ("RemoveData", true), ("RemoveOEM", true), ("ZeroOutEntireDisk", false)); }

    public void RemovePartitions()
    {
        MayErase();
        foreach (var partition in Find("MSFT_Partition", $"DiskNumber = {number}")) { StillThere(); Call(partition, "DeleteObject"); }
    }

    public void MakeGpt()
    {
        MayErase();
        const ushort gpt = 2;
        switch (Layout().Style)
        {
            case PartitionStyle.None: Call(Disk(), "Initialize", ("PartitionStyle", gpt)); break;
            case PartitionStyle.Mbr: Call(Disk(), "ConvertStyle", ("PartitionStyle", gpt)); break;
        }
        if (Layout().Style != PartitionStyle.Gpt) throw new PrepException(PrepError.Failed, log: "The disk is not GPT");
    }

    public VolumeId CreatePartition()
    {
        MayErase();
        Call(Disk(), "CreatePartition", ("UseMaximumSize", true), ("AssignDriveLetter", false), ("GptType", "{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}"));
        var made = Layout().Partitions.Where(p => !DriveMapper.IsReserved(p)).ToList();
        if (made.Count != 1) throw new PrepException(PrepError.Failed, log: $"{made.Count} partitions instead of one");
        return new(Wait(() => Volumes().Where(v => v.Offset == made[0].Offset).Select(v => v.Id.Value).FirstOrDefault(), "The new volume didn’t appear"));
    }

    public void Format(VolumeId volume, DiskFormat format, string name)
    {
        MayErase();
        var root = Mine(volume);
        var target = Wait(() => Find("MSFT_Volume").FirstOrDefault(v => root.Equals(v["Path"] as string, StringComparison.OrdinalIgnoreCase)), "Windows doesn’t list the new volume");
        Mine(volume);
        Call(target, "Format", ("FileSystem", format.Label()), ("FileSystemLabel", name), ("Full", false));
    }

    // Setting up

    public char? Letter(VolumeId volume) => RawReader.Letter(Mine(volume));

    public bool GiveLetter(VolumeId volume, char letter)
    {
        if (letter is < 'D' or > 'Z') throw new PrepException(PrepError.Refused, log: $"Letter {letter}");
        var root = Mine(volume);
        if (IsTaken(letter)) return false;
        if (PInvoke.SetVolumeMountPoint($@"{letter}:\", root)) return true;
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        if (IsTaken(letter)) return RawReader.Letter(root) is not null;   // assigned in the meantime
        throw Failure("Couldn’t mount it", error);
    }

    static bool IsTaken(char letter) => (PInvoke.GetLogicalDrives() & (1u << (letter - 'A'))) != 0;

    public void AllowLetter(VolumeId volume)
    {
        Mine(volume);
        if (RawReader.Extents(volume) is not [{ Offset: var offset }]) throw new PrepException(PrepError.DriveChanged);
        bool IsBarred() => Layout().Partitions.Any(p => p.Offset == offset && p.NoLetter);
        if (!IsBarred()) return;
        foreach (var partition in Find("MSFT_Partition", $"DiskNumber = {number}").Where(p => Convert.ToInt64(p["Offset"]) == offset))
            Call(partition, "SetAttributes", ("NoDefaultDriveLetter", false));
        if (IsBarred()) throw new PrepException(PrepError.Failed, log: "The partition is still marked to get no letter");
    }

    public void Rename(VolumeId volume, string name)
    {
        if (!PInvoke.SetVolumeLabel(Mine(volume), name)) throw Failure("Couldn’t rename it", new Win32Exception(Marshal.GetLastPInvokeError()));
    }

    public void TurnIndexingOff(VolumeId volume)
    {
        var root = Mine(volume);
        var now = PInvoke.GetFileAttributes(root);
        var wanted = ((FILE_FLAGS_AND_ATTRIBUTES)now & ~FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_DIRECTORY) | FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NOT_CONTENT_INDEXED;
        if (now == uint.MaxValue || !PInvoke.SetFileAttributes(root, wanted)) throw Failure("Couldn’t turn indexing off", new Win32Exception(Marshal.GetLastPInvokeError()));
    }

    public void CreateFolders(VolumeId volume, ImmutableArray<string> folders)
    {
        try { FolderTree.Create(folders, Mine(volume)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, "Couldn’t make the folders", e.Message); }
    }

    public int MissingFolders(VolumeId volume, ImmutableArray<string> folders)
    {
        var root = Mine(volume);
        return folders.Count(f => !Directory.Exists(Path.Combine(root, f)));
    }

    // Asking Windows

    ManagementObject Disk()
    {
        StillThere();
        var found = Find("MSFT_Disk", $"Number = {number}");
        if (found is not [var disk] || !device.Path.Equals(disk["Path"] as string, StringComparison.OrdinalIgnoreCase) || new Bytes(Convert.ToInt64(disk["Size"])) != device.Size)
            throw new PrepException(PrepError.DriveChanged, log: $"Windows lists {found.Count} disks as number {number}, or another one");
        if (disk["IsBoot"] is not false || disk["IsSystem"] is not false) throw new PrepException(PrepError.Refused);
        return disk;
    }

    List<ManagementObject> Find(string kind, string? where = null)
    {
        try
        {
            using var search = new ManagementObjectSearcher(storage, new ObjectQuery($"SELECT * FROM {kind}{(where is null ? "" : $" WHERE {where}")}"));
            return [.. search.Get().Cast<ManagementObject>()];
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, log: $"{kind}: {e.Message}"); }
    }

    static void Call(ManagementObject target, string method, params (string Name, object Value)[] values)
    {
        var step = $"{target.ClassPath.ClassName}.{method}";
        try
        {
            using var input = target.GetMethodParameters(method);
            foreach (var (name, value) in values) input[name] = value;
            using var answer = target.InvokeMethod(method, input, null);
            var code = Convert.ToUInt32(answer["ReturnValue"]);
            if (code == 0) return;
            var more = answer["ExtendedStatus"] is ManagementBaseObject status ? $" {status["Message"]}" : $" {answer["ExtendedStatus"]}";
            throw new PrepException(code switch
            {
                6 => PrepError.InUse, 41002 or 43006 => PrepError.ReadOnly, 41003 => PrepError.Offline, 43001 => PrepError.CannotFormat, 41015 => PrepError.DriveChanged,
                _ => PrepError.Failed,
            }, log: $"{step}: {code}{more}");
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { throw new PrepException(PrepError.Failed, log: $"{step}: {e.Message}"); }
    }

    T Wait<T>(Func<T?> look, string otherwise) where T : class
    {
        for (var until = DateTime.UtcNow.AddSeconds(20); DateTime.UtcNow < until; Thread.Sleep(250))
        {
            StillThere();
            if (look() is { } found) return found;
        }
        throw new PrepException(PrepError.Failed, log: otherwise);
    }

    static PrepException Failure(string words, Win32Exception error) => new((WIN32_ERROR)error.NativeErrorCode switch
    {
        WIN32_ERROR.ERROR_ACCESS_DENIED => PrepError.NoAccess, WIN32_ERROR.ERROR_WRITE_PROTECT => PrepError.ReadOnly, _ => PrepError.Failed,
    }, words, $"{error.NativeErrorCode}: {error.Message}");
}
