using System.Text.Json;
using System.Text.Json.Serialization;

namespace DrivePrep;

/// <summary>How drives were formatted last time, offered again for the next ones.</summary>
public sealed record Recipe(DiskFormat Format = DiskFormat.ExFat, bool IndexingOff = true, bool AddsFolders = false);

/// <summary>Where things are remembered. Without a file, as in the demo, nothing is.</summary>
public sealed record Storage(string? RecipeFile, TemplateStore Folders, ActivityLog Activity)
{
    public static Storage Demo => new(null, new TemplateStore(null), new ActivityLog(null));

    public static Storage Standard() => new(
        Path.Combine(TemplateStore.StandardFolder, "settings.json"),
        new TemplateStore(TemplateStore.StandardFile), new ActivityLog(ActivityLog.StandardFile));

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    internal Recipe LoadRecipe()
    {
        try { return RecipeFile is null ? new() : JsonSerializer.Deserialize<Recipe>(File.ReadAllText(RecipeFile), Json) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    /// <summary>Stores only the last options, so a failure is ignored.</summary>
    internal void SaveRecipe(Recipe recipe)
    {
        if (RecipeFile is null) return;
        try
        {
            SafeFile.MakeFolderFor(RecipeFile);
            File.WriteAllText(RecipeFile, JsonSerializer.Serialize(recipe, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
