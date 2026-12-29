namespace PrepKit.Tests;

public sealed class FileSearchTests : IDisposable
{
    readonly TemporaryFolder temporary = new();
    string Folder => temporary.Path;
    public void Dispose() => temporary.Dispose();

    string Root => Folder + @"\";
    void Put(string path)
    {
        var file = Path.Combine(Folder, path);
        SafeFile.MakeFolderFor(file);
        File.WriteAllText(file, "x");
    }

    [Fact]
    public void NothingAndOnlyFolders()
    {
        Assert.True(FileSearch.HoldsNoFiles(Root));
        Directory.CreateDirectory(Path.Combine(Folder, @"Footage\A_Cam"));
        Assert.True(FileSearch.HoldsNoFiles(Root));
    }

    [Theory]
    [InlineData(@"A001.mov")]
    [InlineData(@"Footage\A_Cam\A001.mov")]
    [InlineData(@"$RECYCLE.BIN\S-1-5-21\$RABC.mov")]
    [InlineData(@"Footage\desktop.ini")]
    [InlineData(@"Footage\System Volume Information\A001.mov")]
    public void AnyFileCounts(string path)
    {
        Put(path);
        Assert.False(FileSearch.HoldsNoFiles(Root));
    }

    [Fact]
    public void WhatWindowsPutsThereDoesNot()
    {
        Put(@"System Volume Information\WPSettings.dat");
        Put(@"$RECYCLE.BIN\S-1-5-21\desktop.ini");
        Assert.True(FileSearch.HoldsNoFiles(Root));
    }

    [Fact]
    public void TooManyFoldersToLookThroughIsNotEmpty()
    {
        for (var n = 0; n < 12; n++) Directory.CreateDirectory(Path.Combine(Folder, $"F{n}"));
        Assert.False(FileSearch.HoldsNoFiles(Root, mostFolders: 10));
    }

    [Fact]
    public void AFolderThatIsNotThereIsNotEmpty() => Assert.False(FileSearch.HoldsNoFiles(Path.Combine(Folder, "gone") + @"\"));
}
