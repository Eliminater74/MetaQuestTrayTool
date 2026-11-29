using IOPath = System.IO.Path;

namespace MetaQuestTrayTool.Services;

public static class AppPaths
{
    /// <summary>
    /// Development and test isolation (TST-004): when this variable names an absolute folder, every settings,
    /// log, snapshot, latch, and history file lives there instead of %AppData%\MetaQuestTrayTool. Unset (the
    /// installed default) changes nothing. The single-instance mutex is not affected, so an isolated build still
    /// refuses to run beside the installed tray and cannot take over its ADB, runtime, or headset ownership.
    /// </summary>
    public const string DataDirectoryVariable = "METAQUESTTRAYTOOL_DATA_DIR";

    public static string AppDataDirectory { get; } = ResolveDataDirectory(
        Environment.GetEnvironmentVariable(DataDirectoryVariable),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    public static bool IsDataDirectoryOverridden { get; } = !string.Equals(
        AppDataDirectory,
        IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MetaQuestTrayTool"),
        StringComparison.OrdinalIgnoreCase);

    internal static string ResolveDataDirectory(string? overrideValue, string applicationData)
    {
        var standard = IOPath.Combine(applicationData, "MetaQuestTrayTool");
        if (string.IsNullOrWhiteSpace(overrideValue))
        {
            return standard;
        }

        var trimmed = overrideValue.Trim();
        try
        {
            return IOPath.IsPathFullyQualified(trimmed) ? IOPath.GetFullPath(trimmed) : standard;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.PathTooLongException)
        {
            return standard;
        }
    }

    public static string SettingsFile { get; } = IOPath.Combine(AppDataDirectory, "settings.json");
    public static string LogFile { get; } = IOPath.Combine(AppDataDirectory, "app.log");
    public static string ArtworkDirectory { get; } = IOPath.Combine(AppDataDirectory, "artwork");
    public static string ScreenshotsDirectory { get; } = IOPath.Combine(AppDataDirectory, "screenshots");
    public static string CapturesDirectory { get; } = IOPath.Combine(AppDataDirectory, "captures");
    public static string PropertyRecoveryFile { get; } = IOPath.Combine(AppDataDirectory, "headset-property-recovery.json");
    public static string GpuThermalLatchFile { get; } = IOPath.Combine(AppDataDirectory, "gpu-thermal-latch.json");
    public static string BenchmarkHistoryFile { get; } = IOPath.Combine(AppDataDirectory, "benchmark-history.json");
    public static string ComparisonHistoryFile { get; } = IOPath.Combine(AppDataDirectory, "comparison-history.json");

    /// <summary>Settings backups written just before an in-app update starts Setup.</summary>
    public static string UpdateBackupsDirectory { get; } = IOPath.Combine(AppDataDirectory, "update-backups");

    public static void EnsureAppDataDirectory()
    {
        System.IO.Directory.CreateDirectory(AppDataDirectory);
        System.IO.Directory.CreateDirectory(ArtworkDirectory);
        System.IO.Directory.CreateDirectory(ScreenshotsDirectory);
        System.IO.Directory.CreateDirectory(CapturesDirectory);
    }
}
