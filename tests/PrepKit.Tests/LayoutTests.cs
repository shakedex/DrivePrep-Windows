using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.System.Ioctl;

namespace PrepKit.Tests;

/// <summary>What Windows answers about the partitions of a disk.</summary>
public class LayoutTests
{
    static byte[] Answer(PARTITION_STYLE style, uint signature = 0, params PARTITION_INFORMATION_EX[] partitions)
    {
        var answer = new byte[Math.Max(DRIVE_LAYOUT_INFORMATION_EX.SizeOf(partitions.Length), Unsafe.SizeOf<DRIVE_LAYOUT_INFORMATION_EX>())];
        ref var layout = ref MemoryMarshal.AsRef<DRIVE_LAYOUT_INFORMATION_EX>(answer);
        layout.PartitionStyle = (uint)style;
        layout.PartitionCount = (uint)partitions.Length;
        if (style == PARTITION_STYLE.PARTITION_STYLE_MBR) layout.Mbr.Signature = signature;
        partitions.CopyTo(layout.PartitionEntry.AsSpan(partitions.Length));
        return answer;
    }

    static PARTITION_INFORMATION_EX Mbr(byte type, long offset, long length)
    {
        var made = new PARTITION_INFORMATION_EX { StartingOffset = offset, PartitionLength = length };
        made.Mbr.PartitionType = type;
        return made;
    }

    static RawDisk Read(byte[] answer) => Assert.IsType<RawDisk>(RawReader.Layout(answer));

    [Fact]
    public void ADiskWithoutATableIsDescribedAsAnEmptyMbrOne()
    {
        // This is what a blank disk looks like. It must not be shown as "No volumes".
        Assert.Equal(PartitionStyle.None, Read(Answer(PARTITION_STYLE.PARTITION_STYLE_MBR)).Style);
        Assert.Equal(PartitionStyle.None, Read(Answer(PARTITION_STYLE.PARTITION_STYLE_MBR, 0, Mbr(0, 0, 0), Mbr(0, 0, 0))).Style);
        Assert.Equal(PartitionStyle.None, Read(Answer(PARTITION_STYLE.PARTITION_STYLE_RAW)).Style);
    }

    [Fact]
    public void AnMbrTableWithASignatureIsATable()
    {
        var empty = Read(Answer(PARTITION_STYLE.PARTITION_STYLE_MBR, 0x1234));
        Assert.Equal((PartitionStyle.Mbr, 0x1234u, 0), (empty.Style, empty.MbrSignature, empty.Partitions.Length));
        // A stick can have partitions and no signature.
        var stick = Read(Answer(PARTITION_STYLE.PARTITION_STYLE_MBR, 0, Mbr(7, 1 << 20, 900), Mbr(0, 0, 0)));
        Assert.Equal(new RawPartition("07", null, 1 << 20, new(900)), Assert.Single(stick.Partitions));
        Assert.Equal(PartitionStyle.Mbr, stick.Style);
    }

    [Fact]
    public void AGptTableKeepsItsIdsAndMarks()
    {
        var (type, id) = (Guid.Parse("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7"), Guid.Parse("7D0F8C6E-0000-4000-8000-000000000001"));
        var made = new PARTITION_INFORMATION_EX { StartingOffset = 1 << 20, PartitionLength = 900 };
        made.Gpt.PartitionType = type;
        made.Gpt.PartitionId = id;
        made.Gpt.Attributes = GPT_ATTRIBUTES.GPT_BASIC_DATA_ATTRIBUTE_NO_DRIVE_LETTER;
        var disk = Read(Answer(PARTITION_STYLE.PARTITION_STYLE_GPT, 0, made));
        Assert.Equal(PartitionStyle.Gpt, disk.Style);
        Assert.Equal(new RawPartition("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7", "7D0F8C6E-0000-4000-8000-000000000001", 1 << 20, new(900)) { NoLetter = true }, Assert.Single(disk.Partitions));
    }

    [Fact]
    public void AnAnswerThatIsCutShortIsNoAnswer()
    {
        var whole = Answer(PARTITION_STYLE.PARTITION_STYLE_MBR, 0x1234, Mbr(7, 1 << 20, 900), Mbr(7, 1 << 30, 900));
        Assert.Null(RawReader.Layout(whole[..^1]));
        Assert.Null(RawReader.Layout(whole[..4]));
        Assert.Null(RawReader.Layout([]));
    }
}
