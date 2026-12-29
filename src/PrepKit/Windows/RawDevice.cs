using Windows.Win32.Storage.FileSystem;

namespace PrepKit;

/// <summary>The USB device a drive is on. <paramref name="Id"/> is Windows' name for it, shared by both bays of an enclosure.</summary>
sealed record UsbDevice(string Id, long? BitsPerSecond, string? Serial);

/// <summary>What Windows says about one disk, before anything is made of it.</summary>
sealed record RawDevice
{
    public required string Path { get; init; }
    /// <summary>Null when Windows gave no answer.</summary>
    public DiskNumber? Number { get; init; }
    public STORAGE_BUS_TYPE Bus { get; init; }
    public string Vendor { get; init; } = "";
    public string Product { get; init; } = "";
    public string Serial { get; init; } = "";
    public Bytes Size { get; init; }
    /// <summary>The medium can leave without the device: cards, but Windows says so of sticks too.</summary>
    public bool HasRemovableMedia { get; init; }
    /// <summary>False for a card reader without a card.</summary>
    public bool HasMedia { get; init; } = true;
    /// <summary>Goes up when another card is put in. Null when Windows can't say.</summary>
    public uint? MediaChanges { get; init; }
    /// <summary>It hangs, so nothing was asked that has to reach the medium.</summary>
    public bool IsStuck { get; init; }
    public bool IsOffline { get; init; }
    public bool IsReadOnly { get; init; }
    /// <summary>Null when Windows gave no answer.</summary>
    public RawDisk? Layout { get; init; }
    public UsbDevice? UsbDevice { get; init; }
    /// <summary>Null when Windows gave no answer.</summary>
    public bool? IsRemovable { get; init; }
    public bool? IsPartOfComputer { get; init; }
    /// <summary>Whether what an NVMe drive is plugged into is outside the computer too. False for a slot. Null when Windows gave no answer.</summary>
    public bool? IsInEnclosure { get; init; }
    public bool IsThunderbolt { get; init; }
}

enum VolumeAnswer { Read, Unrecognised, Locked, Denied, Failed }

/// <summary>What Windows says about one volume.</summary>
sealed record RawVolume(VolumeId Id, long Offset, Bytes Length)
{
    public VolumeAnswer Answer { get; init; } = VolumeAnswer.Failed;
    public string Label { get; init; } = "";
    public string Filesystem { get; init; } = "";
    public uint Serial { get; init; }
    public char? Letter { get; init; }
    public Bytes Total { get; init; }
    public Bytes Free { get; init; }
    public bool IsReadOnly { get; init; }
    public bool? IndexingOff { get; init; }
    public bool HoldsNoFiles { get; init; }
    public Bytes? LeftoverBytes { get; init; }
}
