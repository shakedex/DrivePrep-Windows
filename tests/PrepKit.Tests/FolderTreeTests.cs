namespace PrepKit.Tests;

public sealed class FolderTreeTests : IDisposable
{
    readonly TemporaryFolder folder = new();
    public void Dispose() => folder.Dispose();

    [Fact]
    public void FolderTreeFromIndentedText() => Assert.Equal(
        ["Footage", @"Footage\A_Cam", @"Footage\B_Cam", @"Footage\B_Cam\Proxies", "Audio", @"Audio\..-escape"],
        FolderTree.Paths("Footage\n  A_Cam\n  B_Cam\n    Proxies\nAudio\n\n  ../escape\n"));

    [Fact] public void CharactersWindowsCannotUseBecomeDashes() => Assert.Equal(["A-B-C-D-E-F"], FolderTree.Paths("A<B|C?D\\E:F"));
    [Fact] public void HebrewNamesStay() => Assert.Equal(["צילומים", @"צילומים\מצלמה א"], FolderTree.Paths("צילומים\n  מצלמה א"));
    [Fact] public void TheSameFolderTwiceIsMadeOnce() => Assert.Equal(["A", @"A\B"], FolderTree.Paths("A\r\n\tB\r\nA\r\n\tB\r\n.\r\n.."));

    [Fact]
    public void FoldersAreMadeAndExistingOnesStay()
    {
        Directory.CreateDirectory(folder.File("Footage"));
        File.WriteAllText(folder.File(@"Footage\clip.mov"), "x");
        FolderTree.Create(["Footage", @"Footage\A_Cam"], folder.Path);
        Assert.True(Directory.Exists(folder.File(@"Footage\A_Cam")));
        Assert.True(File.Exists(folder.File(@"Footage\clip.mov")));
    }

    [Theory]
    [InlineData(@"..\outside")]
    [InlineData(@"A\..\..\outside")]
    [InlineData(@"C:\driveprep-outside")]
    [InlineData(@"\driveprep-outside")]
    [InlineData("")]
    public void FoldersCannotLandOutsideTheDrive(string path)
    {
        var root = Directory.CreateDirectory(folder.File("root")).FullName;
        Assert.Equal(PrepError.Refused, Assert.Throws<PrepException>(() => FolderTree.Create(["fine", path], root)).Error);
        Assert.Empty(Directory.GetFileSystemEntries(root));
        Assert.Equal([root], Directory.GetFileSystemEntries(folder.Path));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("null")]
    public void AnUnreadableFolderFileIsNeverOverwritten(string broken)
    {
        var file = folder.File("templates.json");
        File.WriteAllText(file, broken);
        var store = new TemplateStore(file);
        Assert.Equal("", store.Load());
        Assert.True(store.IsUnreadable);
        Assert.Throws<PrepException>(() => store.Save("Footage"));
        Assert.Throws<PrepException>(() => new TemplateStore(file).Save("Footage"));
        Assert.Equal(broken, File.ReadAllText(file));
    }

    [Fact]
    public void SavedFoldersComeBack()
    {
        var file = folder.File(@"new\templates.json");
        var store = new TemplateStore(file);
        Assert.Equal("Footage\nAudio\nReports", store.Load());
        store.Save("Footage\n  Day_01\nצליל");
        Assert.Equal("Footage\n  Day_01\nצליל", new TemplateStore(file).Load());
    }

    [Fact]
    public void WithoutAFileNothingIsSaved()
    {
        var store = new TemplateStore(null);
        store.Save("Other");
        Assert.Equal("Footage\nAudio\nReports", store.Load());
        Assert.False(store.IsUnreadable);
    }
}
