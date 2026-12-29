using System.Globalization;

namespace PrepKit.Tests;

public class NamesTests
{
    static string Many(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Theory]
    [InlineData("PROD_01", DiskFormat.ExFat, null)]
    [InlineData("ELEVEN_CHAR", DiskFormat.ExFat, null)]
    [InlineData("TWELVE_CHARS", DiskFormat.ExFat, "11 characters max")]
    [InlineData("TWELVE_CHARS", DiskFormat.Ntfs, null)]
    [InlineData("A?B", DiskFormat.Ntfs, "Can’t use \" * < > ? \\ |")]
    [InlineData("A|B", DiskFormat.ExFat, "Can’t use \" * < > ? \\ |")]
    [InlineData("A/B", DiskFormat.Ntfs, "Can’t use / or :")]
    [InlineData("A:B", DiskFormat.ExFat, "Can’t use / or :")]
    [InlineData(".A", DiskFormat.ExFat, "Can’t start with a dot")]
    [InlineData("A\u0007", DiskFormat.ExFat, "Has a character that can’t be used")]
    [InlineData("", null, "Needs a name")]
    public void Problems(string name, DiskFormat? format, string? problem) => Assert.Equal(problem, Names.Problem(name, format));

    [Fact]
    public void LengthIsCountedAsWindowsDoes()
    {
        Assert.Null(Names.Problem(Many("א", 11), DiskFormat.ExFat));
        Assert.Null(Names.Problem(Many("🎬", 5), DiskFormat.ExFat));
        Assert.NotNull(Names.Problem(Many("🎬", 6), DiskFormat.ExFat));
        Assert.Null(Names.Problem(Many("א", 32), DiskFormat.Ntfs));
        Assert.Equal("32 characters max", Names.Problem(Many("A", 33), DiskFormat.Ntfs));
    }

    [Fact]
    public void Numbering()
    {
        Assert.Equal(["PROD_01", "PROD_02", "PROD_03"], Names.Numbered("PROD_01", 3));
        Assert.Equal(["PROD_01", "PROD_02"], Names.Numbered(" PROD ", 2));
        Assert.Equal(["A009", "A010"], Names.Numbered("A009", 2));
        Assert.Equal(["99999999999999999999", "99999999999999999999"], Names.Numbered("99999999999999999999", 2));
    }

    [Theory]
    [InlineData("CON", false)]
    [InlineData("nul.txt", false)]
    [InlineData("COM1", false)]
    [InlineData("LPT¹", false)]
    [InlineData("Day 1.", false)]
    [InlineData("Console", true)]
    [InlineData("COM10", true)]
    [InlineData("Day 1", true)]
    public void NamesWindowsReservesAreMarked(string name, bool fine) => Assert.Equal(fine, Names.FolderProblem(name) is null);

    [Fact]
    public void AnotherRegionChangesNothing()
    {
        var before = CultureInfo.CurrentCulture;
        using var folder = new TemporaryFolder();
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1.5 TB", ByteText.For(new(1_500_000_000_000)));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Equal(["PROD_01", "PROD_02"], Names.Numbered("PROD_01", 2));
            var drive = new Drive("d", "T7", new(1_500), "USB", new Link(Serial: "S1"), []);
            var list = new ProtectedDrives(folder.File("p.json"));
            list.Protect(drive);
            Assert.True(list.Now().Covers(drive));
            Assert.Contains("1500", File.ReadAllText(list.File));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
