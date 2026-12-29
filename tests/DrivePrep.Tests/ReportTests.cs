using static DrivePrep.Tests.Make;

namespace DrivePrep.Tests;

/// <summary>What Copy Details gives.</summary>
public class ReportTests
{
    static DriveItem Failed(string log) => new(Drive(id: @"\\?\usbstor#disk&ven_test#SERIAL9#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}",
        serial: "SERIAL9", size: 2 * TB, volumes: Volume()))
    {
        Trouble = Trouble.From("Couldn’t erase", new PrepException(PrepError.Failed, "The disk is in use", log)),
    };

    [Fact]
    public void AFailedEraseGivesTheStepAndItsFullError() => Assert.Equal("""
        DrivePrep 0.0.0, Windows 10.0.26100
        Test SSD, 2 TB, exFAT, USB 3.2, 10 Gb/s
        Couldn’t erase
        The disk is in use

        Clear: error 40002
        Access denied
        """.ReplaceLineEndings("\n"), Failed("Clear: error 40002\nAccess denied").Report("0.0.0", "10.0.26100"));

    [Fact]
    public void SerialsAndIdsAreLeftOut()
    {
        var text = Failed(@"serial9, 0A1B2C3D-1111-2222-3333-0123456789AB, {0a1b2c3d-1111-2222-3333-0123456789ab}, 1A2B-3C4D, "
            + @"\\?\Volume{0a1b2c3d-1111-2222-3333-0123456789ab}\ and \\?\usbstor#disk&ven_test#SERIAL9#x, error 0x80042413").Report("1", "1") ?? "";
        Assert.Contains("0x80042413", text);
        foreach (var part in new[] { "serial9", "0a1b2c3d", "1a2b", "usbstor", "volume{" })
            Assert.DoesNotContain(part, text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("error 0x80042413", text);
    }

    [Fact]
    public void WarningsCanBeCopiedAndSuccessCannot()
    {
        var item = Item(Volume());
        Assert.Null(item.Report("1", "1"));
        item.Stage = new Stage.Done("Ready", []);
        Assert.Null(item.Report("1", "1"));
        item.Stage = new Stage.Done("Ready", ["Indexing is still on"]);
        Assert.Contains("Indexing is still on", item.Report("1", "1"));
    }
}
