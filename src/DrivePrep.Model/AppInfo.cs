namespace DrivePrep;

public static class AppInfo
{
    /// <summary>What Windows knows the app by. The installer gives it to the Start menu entry, or no notification would show.</summary>
    public const string Id = "shakedex.DrivePrep";
    public static string Version { get; } = typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public static string WindowsVersion { get; } = Environment.OSVersion.Version.ToString(3);
}
