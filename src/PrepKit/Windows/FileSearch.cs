namespace PrepKit;

/// <summary>A large new NTFS drive uses more than the empty limit by itself. Only a search can tell that it is empty.</summary>
static class FileSearch
{
    /// <summary>True only when every folder was looked through and there is no file. Stops at the first one.</summary>
    public static bool HoldsNoFiles(string root, int mostFolders = 5000)
    {
        var waiting = new Stack<string>([root]);
        var options = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0, ReturnSpecialDirectories = false };
        try
        {
            for (var looked = 0; waiting.TryPop(out var folder); looked++)
            {
                if (looked == mostFolders) return false;
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
                {
                    var isAtTop = folder == root;
                    if (entry is not DirectoryInfo)
                    {
                        // Windows puts one in each user's part of the Recycle Bin.
                        if (entry.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) && IsInRecycleBin(root, folder)) continue;
                        return false;
                    }
                    if (entry.LinkTarget is not null) return false;   // leads elsewhere: not for us to follow
                    if (isAtTop && entry.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                    waiting.Push(entry.FullName);
                }
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static bool IsInRecycleBin(string root, string folder)
    {
        var parts = Path.GetRelativePath(root, folder).Split('\\');
        return parts.Length == 2 && parts[0].Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase);
    }
}
