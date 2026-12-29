using System.Text;

namespace PrepKit;

/// <summary>Files that must never be half written.</summary>
public static class SafeFile
{
    public static void MakeFolderFor(string file) => Directory.GetParent(Path.GetFullPath(file))?.Create();

    /// <summary>The new text is on the disk before it takes the place of the old one.</summary>
    public static void Replace(string file, string text)
    {
        var part = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(new UTF8Encoding(false).GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            File.Move(part, file, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Null only when there is no such file. Doesn't get in the way of a program that is replacing it.</summary>
    public static string? Read(string file)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, new UTF8Encoding(false, throwOnInvalidBytes: true));
                return reader.ReadToEnd();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            // Another program may be replacing it at this very moment.
            catch (Exception e) when (attempt < 4 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(40); }
        }
    }
}
