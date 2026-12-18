using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MokLingo.Core.Settings;

/// <summary>Loads/saves AppSettings as human-readable JSON (atomic write through a temp file).</summary>
public static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return AppSettings.CreateDefault();
        try
        {
            return Deserialize(File.ReadAllText(path, Encoding.UTF8)) ?? AppSettings.CreateDefault();
        }
        catch
        {
            // Keep a copy of the unreadable file so the next Save cannot silently destroy the user's data.
            try { File.Copy(path, path + ".corrupt", overwrite: true); } catch { /* best effort */ }
            return AppSettings.CreateDefault();
        }
    }

    public static AppSettings? Deserialize(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        settings?.Normalize();
        return settings;
    }

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, JsonOptions);

    public static void Save(string path, AppSettings settings)
    {
        settings.Normalize();
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Serialize(settings), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
