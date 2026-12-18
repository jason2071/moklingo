namespace MokLingo.Core;

/// <summary>Well-known local data locations: %LOCALAPPDATA%\MokLingo\ (settings.json, secrets.dat, cache.db, logs\).</summary>
public static class AppPaths
{
    public const string AppName = "MokLingo";

    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string SecretsFile => Path.Combine(DataDir, "secrets.dat");
    public static string CacheFile => Path.Combine(DataDir, "cache.db");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string LogFile => Path.Combine(LogsDir, $"app-{DateTime.Now:yyyyMMdd}.log");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
    }
}
