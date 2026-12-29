using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DrivePrep;

public enum ActivityOutcome { Good, Warning, Bad, Stopped }

/// <summary>One thing the app did to a drive, and how it ended.</summary>
/// <param name="Was">The names it had before, when the job changed them.</param>
/// <param name="Reason">Why it failed, in one line.</param>
/// <param name="Report">What Copy Details gives.</param>
public sealed record Activity(Guid Id, DateTimeOffset Date, string Drive, string? Was, string Model, Bytes Size, string? Serial, string Job,
    string Result, ActivityOutcome Outcome, string? Reason, string? Report, double? WriteMBps, double? ReadMBps, double? SlowedToMBps)
{
    [JsonIgnore]
    public string DriveWords => Model + (string.IsNullOrEmpty(Serial) ? "" : " …" + Serial[^Math.Min(4, Serial.Length)..]) + (Was is null ? "" : $", was {Was}");

    public bool Matches(string search) => search.Trim() is var words
        && (words.Length == 0 || new[] { Drive, Was, Model, Serial, Job, Result, Reason }
            .Any(t => t?.Contains(words, StringComparison.CurrentCultureIgnoreCase) == true));
}

/// <summary>
/// The activity log, newest first. Stored locally as JSON lines.
/// Lines are only ever added, so nothing that is already there can be lost, readable or not.
/// </summary>
public sealed class ActivityLog : Observable
{
    readonly string? file;   // null in the demo, which saves nothing

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string StandardFile => Path.Combine(TemplateStore.StandardFolder, "activity.jsonl");

    public ActivityLog(string? file)
    {
        this.file = file;
        if (file is null) return;
        try
        {
            foreach (var line in File.ReadLines(file).Where(l => l.Length > 0))
                if (Read(line) is { } entry) Entries.Insert(0, entry); else CannotRead = true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { CannotRead = true; }
    }

    public ObservableCollection<Activity> Entries { get; } = [];
    public bool CannotRead { get; }
    public bool CannotSave { get; private set; }

    static Activity? Read(string line)
    {
        try { return JsonSerializer.Deserialize<Activity>(line, Json) is { Drive: not null, Model: not null, Job: not null, Result: not null } entry ? entry : null; }
        catch (JsonException) { return null; }
    }

    public void Add(Activity entry)
    {
        Entries.Insert(0, entry);
        if (file is null) return;
        try
        {
            SafeFile.MakeFolderFor(file);
            using var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            var line = JsonSerializer.Serialize(entry, Json) + "\n";
            if (stream.Length > 0)   // a crash in the middle of a line: start on a new one
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n') line = "\n" + line;
            }
            stream.Seek(0, SeekOrigin.End);
            stream.Write(Encoding.UTF8.GetBytes(line));
            CannotSave = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { CannotSave = true; }
        Changed();
    }
}

/// <summary>The list as a spreadsheet.</summary>
public static class ActivityCsv
{
    static readonly string[] Titles =
        ["Date", "Drive", "Was", "Model", "Size (GB)", "Serial", "Job", "Result", "Reason", "Write MB/s", "Read MB/s", "Slowed to MB/s"];

    /// <summary>Starts with the mark that makes Excel read Hebrew and other letters correctly.</summary>
    public static string Text(IEnumerable<Activity> entries) => "\uFEFF" + string.Concat(entries.Select(e => new[]
    {
        e.Date.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        Words(e.Drive), Words(e.Was), Words(e.Model), (e.Size.Value / Bytes.GB.Value).ToString(CultureInfo.InvariantCulture), Words(e.Serial), e.Job, e.Result,
        Words(e.Reason), Number(e.WriteMBps), Number(e.ReadMBps), Number(e.SlowedToMBps),
    }).Prepend(Titles).Select(row => string.Join(',', row.Select(Cell)) + "\r\n"));

    static string Number(double? value) => value is { } number ? Math.Round(number).ToString("0", CultureInfo.InvariantCulture) : "";

    /// <summary>A spreadsheet would run a name that starts like a formula.</summary>
    static string Words(string? text) => text is { Length: > 0 } && "=+-@\t\r".Contains(text[0]) ? "'" + text : text ?? "";

    static string Cell(string text) => text.AsSpan().ContainsAny("\",\r\n") ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
}
