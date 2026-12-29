using System.Collections.Immutable;

namespace PrepKit;

/// <summary>Everything the <see cref="Prepper"/> does to a drive goes through here, so its order can be tested without one.</summary>
interface IDisks
{
    /// <summary>Null when the drive isn't there, or when this computer's Windows uses it.</summary>
    Drive? Read(string id);
    IDisk Open(string id);
}

/// <summary>
/// One disk, for as long as it stays plugged in. After it was unplugged every call fails, also when it is plugged in again.
/// </summary>
interface IDisk : IDisposable
{
    /// <summary>Fails when the disk was unplugged, or isn't the one that was opened.</summary>
    void StillThere();
    /// <summary>Keeps other programs out of every volume on it, also those without a letter, until disposed.</summary>
    /// <param name="waited">Something was using it first, and may have put files on it.</param>
    IDisposable LockVolumes(out bool waited);
    /// <summary>Only when nothing uses it. The reader stays.</summary>
    void EjectCard();
    /// <summary>What is on it now, as it says itself.</summary>
    RawDisk Layout();
    void Clear();
    void RemovePartitions();
    void MakeGpt();
    /// <summary>One partition over the whole disk, without a letter. Returns its volume.</summary>
    VolumeId CreatePartition();
    void Format(VolumeId volume, DiskFormat format, string name);
    char? Letter(VolumeId volume);
    /// <summary>False when the letter turned out to be taken.</summary>
    bool GiveLetter(VolumeId volume, char letter);
    /// <summary>A volume marked "no letter" gets none on the next computer either.</summary>
    void AllowLetter(VolumeId volume);
    void Rename(VolumeId volume, string name);
    void TurnIndexingOff(VolumeId volume);
    void CreateFolders(VolumeId volume, ImmutableArray<string> folders);
    /// <summary>Those that aren't there.</summary>
    int MissingFolders(VolumeId volume, ImmutableArray<string> folders);
}
