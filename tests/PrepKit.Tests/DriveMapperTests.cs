using Windows.Win32.Storage.FileSystem;

namespace PrepKit.Tests;

public class DriveMapperTests
{
    const long GB = 1_000_000_000;
    const string Basic = "EBD0A0A2-B9E5-4433-87C0-68B6B72699C7";
    const string Efi = "C12A7328-F81F-11D2-BA4B-00A0C93EC93B";

    static RawDevice Device(PartitionStyle style = PartitionStyle.Gpt, params RawPartition[] partitions) => new()
    {
        Path = @"\\?\usbstor#disk&ven_samsung#1", Number = new(3), Bus = STORAGE_BUS_TYPE.BusTypeUsb, Vendor = "Samsung ", Product = "PSSD T7 Shield",
        Size = new(1000 * GB), Layout = new RawDisk(style, 0x1234, [.. partitions]), UsbDevice = new UsbDevice("USB\\VID_04E8&PID_61FB\\S6WZ", 10 * GB, "S6WZ"),
    };
    static RawPartition Partition(string type, long offset = 1 << 20, string? id = "7D0F8C6E-0000-4000-8000-000000000001") => new(type, id, offset, new(900 * GB));
    static RawVolume Volume(string id = "v1", long offset = 1 << 20) => new(new(id), offset, new(900 * GB))
    {
        Answer = VolumeAnswer.Read, Label = "PROD", Filesystem = "NTFS", Serial = 0xABCD, Letter = 'E', Total = new(900 * GB), Free = new(700 * GB), IndexingOff = false,
    };

    /// <summary>An MBR drive with more than four partitions keeps the rest in a frame. A damaged list inside it looks like none.</summary>
    [Theory]
    [InlineData("0F")]
    [InlineData("05")]
    public void AFrameWithNothingReadableInItIsUnreadAndNotBlank(string frame)
    {
        var broken = DriveMapper.Drive(Device(PartitionStyle.Mbr, Partition(frame, id: null)), []);
        Assert.True(broken.HasUnread);
        Assert.False(broken.HoldsNoVolumes);
        Assert.False(Assert.Single(broken.Volumes).CanHaveLetter);
        var fine = DriveMapper.Drive(Device(PartitionStyle.Mbr, Partition(frame, id: null), Partition("07", 2 << 20, null)), [Volume(offset: 2 << 20)]);
        Assert.Equal("PROD", Assert.Single(fine.Volumes).Name);
    }

    [Fact]
    public void TheCardInAReaderIsCounted() =>
        Assert.Equal(7u, DriveMapper.Drive(Device() with { MediaChanges = 7 }, []).MediaChanges);

    [Fact]
    public void AnOrdinaryDrive()
    {
        var drive = DriveMapper.Drive(Device(partitions: Partition(Basic)), [Volume()]);
        Assert.Equal("Samsung PSSD T7 Shield", drive.Model);
        Assert.Equal("USB 3.2, 10 Gb/s", drive.Connection);
        Assert.Equal("S6WZ", drive.Link?.Serial);
        var volume = Assert.Single(drive.Volumes);
        Assert.Equal(("PROD", 'E', "NTFS", new Bytes(200 * GB), true, false), (volume.Name, volume.Letter, volume.Filesystem, volume.UsedBytes ?? Bytes.Zero, volume.Writable, volume.IndexingOff));
        Assert.True(drive.IsFullyRead);
        Assert.Contains("gpt:7D0F8C6E-0000-4000-8000-000000000001", drive.Ids);
        Assert.Contains("vol:NTFS:0000ABCD:900000000000", drive.Ids);
    }

    // Which disks are listed

    [Fact]
    public void UsbIsExternal() => Assert.True(DriveMapper.IsExternal(Device()));

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, true, false)]
    [InlineData(null, false, true, false)]
    [InlineData(true, null, true, false)]
    [InlineData(true, false, false, false)]   // in a slot of the computer that allows swapping
    [InlineData(true, false, null, false)]
    [InlineData(null, null, null, false)]
    public void NvmeIsExternalOnlyWhenEveryAnswerSaysSo(bool? removable, bool? partOfComputer, bool? inEnclosure, bool listed) =>
        Assert.Equal(listed, DriveMapper.IsExternal(Device() with { Bus = STORAGE_BUS_TYPE.BusTypeNvme, UsbDevice = null, IsRemovable = removable, IsPartOfComputer = partOfComputer, IsInEnclosure = inEnclosure }));

    /// <summary>
    /// Windows calls an internal NVMe disk removable and not part of the computer when its slot allows swapping. The slot itself is part of the
    /// computer. An enclosure has a PCIe switch of its own between the two.
    /// </summary>
    [Fact]
    public void AnEnclosureIsNotASlotOfTheComputer()
    {
        (string, bool?) disk = (@"SCSI\DISK&VEN_NVME&PROD_FAST\6&1", false), controller = (@"PCI\VEN_144D&DEV_A808\5&1", false);
        (string, bool?) port = (@"PCI\VEN_8086&DEV_15EF\4&1", false), slot = (@"PCI\VEN_8086&DEV_7A38\3&1", true), root = (@"ACPI\PNP0A08\0", true);
        Assert.True(RawReader.IsInEnclosure([disk, controller, port, port, slot, root]));
        Assert.False(RawReader.IsInEnclosure([disk, controller, slot, root]));
        Assert.False(RawReader.IsInEnclosure([disk, controller, (@"VMBUS\{44C4F61D}\{113E427C}", true), root]));
        Assert.Null(RawReader.IsInEnclosure([disk, controller, (port.Item1, null), slot, root]));   // no answer
        Assert.Null(RawReader.IsInEnclosure([disk, controller]));
        Assert.Null(RawReader.IsInEnclosure([disk]));
        Assert.Null(RawReader.IsInEnclosure([]));
    }

    [Theory]
    [InlineData(11)]   // SATA, which Windows often calls removable
    [InlineData(8)]    // RAID
    [InlineData(9)]    // iSCSI
    [InlineData(10)]   // SAS
    [InlineData(14)]   // virtual
    [InlineData(15)]   // file-backed virtual
    [InlineData(16)]   // Storage Spaces
    [InlineData(0)]    // unknown
    [InlineData(1)]    // SCSI
    public void AnythingElseIsNot(int bus) =>
        Assert.False(DriveMapper.IsExternal(Device() with { Bus = (STORAGE_BUS_TYPE)bus, IsRemovable = true, IsPartOfComputer = false }));

    [Fact]
    public void AReaderWithoutACardIsNoDrive() => Assert.False(DriveMapper.IsExternal(Device() with { HasMedia = false }));

    [Fact]
    public void TheDriveWindowsRunsFromIsNeverListed()
    {
        Assert.True(DriveMapper.IsListed(Device(), windowsDisks: [new(0)]));
        Assert.False(DriveMapper.IsListed(Device(), windowsDisks: [new(0), new(3)]));
        Assert.False(DriveMapper.IsListed(Device(), windowsDisks: null));   // not known: it could be any
    }

    // What a drive is called when Windows can't read it

    [Theory]
    [InlineData("7C3457EF-0000-11AA-AA11-00306543ECAC", "APFS")]
    [InlineData("48465300-0000-11AA-AA11-00306543ECAC", "Mac OS Extended")]
    [InlineData("53746F72-6167-11AA-AA11-00306543ECAC", "Mac OS Extended")]
    [InlineData("0FC63DAF-8483-4772-8E79-3D69D8477DE4", "Linux")]
    [InlineData("CA7D7CCB-63ED-4C53-861C-1742536059CC", "Linux")]
    [InlineData("E75CAF8F-F680-4CEE-AFA3-B001E56EFC2D", "Storage pool")]
    [InlineData("AF9B60A0-1431-4F62-BC68-3311714A69AD", "Dynamic disk")]
    [InlineData("11111111-2222-3333-4444-555555555555", "Unknown")]
    public void APartitionWindowsCannotReadIsUnreadAndNeverEmpty(string type, string name)
    {
        // Windows makes a volume without contents for some of them, and none for others.
        foreach (RawVolume[] volumes in new RawVolume[][] { [], [new(new("v1"), 1 << 20, new(900 * GB)) { Answer = VolumeAnswer.Unrecognised, Letter = 'E' }] })
        {
            var drive = DriveMapper.Drive(Device(partitions: [Partition(Efi, 40), Partition(type)]), volumes);
            var volume = Assert.Single(drive.Volumes);
            Assert.Equal((name, null, false), (volume.Filesystem, volume.UsedBytes, volume.CanHaveLetter));
            Assert.False(drive.IsEmpty);
            Assert.False(drive.HoldsNoVolumes);
            Assert.True(drive.HasUnread);
            Assert.True(drive.IsFullyRead);   // it did answer
        }
    }

    [Fact]
    public void AnMbrMacDriveIsRecognised() =>
        Assert.Equal("Mac OS Extended", DriveMapper.Drive(Device(PartitionStyle.Mbr, Partition("AF", id: null)), []).Volumes[0].Filesystem);

    [Fact]
    public void ALockedBitLockerDrive()
    {
        var drive = DriveMapper.Drive(Device(partitions: Partition(Basic)), [new(new("v1"), 1 << 20, new(900 * GB)) { Answer = VolumeAnswer.Locked, Letter = 'I' }]);
        var volume = Assert.Single(drive.Volumes);
        Assert.Equal(("BitLocker", true, null, 'I'), (volume.Filesystem, volume.IsLocked, volume.UsedBytes, volume.Letter));
        Assert.False(drive.IsEmpty);
        Assert.True(drive.IsFullyRead);
    }

    [Fact]
    public void ContentsThatAreNotRecognisedAreUnknown()
    {
        var drive = DriveMapper.Drive(Device(partitions: Partition(Basic)), [new(new("v1"), 1 << 20, new(900 * GB)) { Answer = VolumeAnswer.Unrecognised, Letter = 'E' }]);
        Assert.Equal(("Unknown", null), (drive.Volumes[0].Filesystem, drive.Volumes[0].UsedBytes));
        Assert.False(drive.Volumes[0].CanHaveLetter);
        Assert.False(drive.IsEmpty);
    }

    [Fact]
    public void AVolumeWithoutALetterIsNotMounted()
    {
        var volume = DriveMapper.Drive(Device(partitions: Partition(Basic)), [Volume() with { Letter = null }]).Volumes[0];
        Assert.False(volume.IsMounted);
        Assert.Null(volume.UsedBytes);
        Assert.True(volume.CanHaveLetter);
    }

    [Fact]
    public void ServicePartitionsAreSkipped()
    {
        var drive = DriveMapper.Drive(Device(partitions: [Partition(Efi, 40), Partition("E3C9E316-0B5C-4DB8-817D-F92DF00215AE", 80)]), []);
        Assert.Empty(drive.Volumes);
        Assert.True(drive.HoldsNoVolumes);
    }

    // No partition table

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // Windows' stand-in: one partition at the very start
    public void ADriveWithoutAPartitionTableIsUnread(bool hasStandIn)
    {
        var style = hasStandIn ? PartitionStyle.Mbr : PartitionStyle.None;
        var partitions = style == PartitionStyle.Mbr ? new[] { Partition("0C", 0, null) } : [];
        var drive = DriveMapper.Drive(Device(style, partitions), style == PartitionStyle.Mbr ? [new(new("v1"), 0, new(900 * GB)) { Answer = VolumeAnswer.Unrecognised, Letter = 'E' }] : []);
        Assert.False(drive.HasPartitionTable);
        Assert.Empty(drive.Volumes);
        Assert.Empty(drive.Ids);
        Assert.True(drive.HasUnread);
        Assert.False(drive.IsEmpty);
        Assert.False(drive.HoldsNoVolumes);
    }

    [Fact]
    public void AStickFormattedWithoutAPartitionTableStillShowsItsVolume()
    {
        var drive = DriveMapper.Drive(Device(PartitionStyle.Mbr, Partition("0C", 0, null)), [Volume(offset: 0) with { Filesystem = "exFAT", IndexingOff = null }]);
        Assert.Equal("exFAT", Assert.Single(drive.Volumes).Filesystem);
        Assert.DoesNotContain(drive.Ids, id => id.StartsWith("mbr:"));
    }

    // No answer

    [Fact]
    public void ADriveThatGivesNoAnswerIsNotFullyRead()
    {
        var silent = DriveMapper.Drive(Device() with { Layout = null }, []);
        Assert.Equal((false, DriveState.CannotBeRead), (silent.IsFullyRead, silent.State));

        var half = DriveMapper.Drive(Device(partitions: Partition(Basic)), [new(new("v1"), 1 << 20, new(900 * GB)) { Answer = VolumeAnswer.Failed, Letter = 'E' }]);
        Assert.False(half.IsFullyRead);
        Assert.False(half.IsEmpty);
    }

    [Fact]
    public void ABlockedVolumeIsNotEmpty()
    {
        var drive = DriveMapper.Drive(Device(partitions: Partition(Basic)), [Volume() with { Answer = VolumeAnswer.Denied }]);
        Assert.True(drive.Volumes[0].IsDenied);
        Assert.False(drive.IsEmpty);
    }

    [Fact]
    public void OfflineAndReadOnly()
    {
        Assert.Equal(DriveState.Offline, DriveMapper.Drive(Device(partitions: Partition(Basic)) with { IsOffline = true, IsReadOnly = true }, []).State);
        var locked = DriveMapper.Drive(Device(partitions: Partition(Basic)) with { IsReadOnly = true }, [Volume()]);
        Assert.Equal((DriveState.ReadOnly, false), (locked.State, locked.Volumes[0].Writable));
    }

    // Serial and connection

    [Theory]
    [InlineData("S6WZ", "DISK", "S6WZ")]
    [InlineData("7&1A2B&0", "DISK", "DISK")]   // made up by Windows, from the port
    [InlineData("7&1A2B&0", "  ", null)]
    [InlineData(null, "DISK", "DISK")]
    public void TheSerial(string? usb, string disk, string? expected) =>
        Assert.Equal(expected, DriveMapper.Drive(Device() with { Serial = disk, UsbDevice = new UsbDevice("g", null, usb) }, []).Link?.Serial);

    [Fact]
    public void Connections()
    {
        Assert.Equal("USB", DriveMapper.Drive(Device() with { UsbDevice = null }, []).Connection);   // never a guess
        var nvme = Device() with { Bus = STORAGE_BUS_TYPE.BusTypeNvme, UsbDevice = null };
        Assert.Equal("NVMe", DriveMapper.Drive(nvme, []).Connection);
        Assert.Equal("Thunderbolt", DriveMapper.Drive(nvme with { IsThunderbolt = true }, []).Connection);
    }

    [Theory]
    [InlineData("Samsung ", "PSSD T7", "Samsung PSSD T7")]
    [InlineData("SanDisk", "SanDisk Extreme", "SanDisk Extreme")]
    [InlineData("", "Portable", "Portable")]
    [InlineData(" ", "  ", "Drive")]
    public void TheModel(string vendor, string product, string expected) =>
        Assert.Equal(expected, DriveMapper.Drive(Device() with { Vendor = vendor, Product = product }, []).Model);
}
