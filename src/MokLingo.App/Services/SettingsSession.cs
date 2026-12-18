using MokLingo.Core.Settings;

namespace MokLingo.App.Services;

/// <summary>
/// Working copy of settings + secrets for the settings window: dirty tracking, validation, save,
/// discard and reset. Pages mutate <see cref="Settings"/> directly and call <see cref="MarkDirty"/>.
/// </summary>
public sealed class SettingsSession
{
    private readonly string _settingsPath;

    public AppSettings Settings { get; private set; }
    public SecretStore Secrets { get; }
    public bool IsDirty { get; private set; }
    public DateTime? LastSavedAt { get; private set; }
    /// <summary>Last hotkey registration failure reported by the engine host (shown on the Hotkeys page).</summary>
    public string HotkeyWarning { get; set; } = "";

    public event Action? DirtyChanged;
    public event Action? Reloaded;

    /// <summary>Raised after settings were written to disk (the engine host restarts a running engine / re-registers hotkeys).</summary>
    public event Action? Saved;

    public SettingsSession(string settingsPath, string secretsPath)
    {
        _settingsPath = settingsPath;
        Secrets = new SecretStore(secretsPath);
        Settings = SettingsStore.Load(settingsPath);
        Settings.Normalize();
    }

    public void MarkDirty()
    {
        if (IsDirty) return;
        IsDirty = true;
        DirtyChanged?.Invoke();
    }

    /// <summary>
    /// Blocking validation: only things the user explicitly typed wrong (Base URL of an enabled provider,
    /// hotkey format/duplicates, hex colours, duplicate ids). A missing model / unfinished default provider is
    /// NOT an error — it is reported by <see cref="Warnings"/> after saving, so configuring one provider never
    /// forces the user to finish another provider first.
    /// </summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        var s = Settings;

        if (s.Providers.Count == 0) errors.Add("ต้องมีผู้ให้บริการ AI อย่างน้อย 1 รายการ");
        foreach (var p in s.Providers)
        {
            var label = string.IsNullOrWhiteSpace(p.Name) ? (string.IsNullOrWhiteSpace(p.Id) ? "(ไม่มีชื่อ)" : p.Id) : p.Name;
            if (string.IsNullOrWhiteSpace(p.Id)) errors.Add($"ผู้ให้บริการ \"{label}\" ไม่มี id");
            if (p.Enabled && !IsValidHttpUrl(p.BaseUrl)) errors.Add($"Base URL ของ \"{label}\" ไม่ถูกต้อง (ต้องขึ้นต้นด้วย http:// หรือ https://)");
        }
        foreach (var id in s.Providers.GroupBy(p => p.Id).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"มีผู้ให้บริการที่ใช้ id ซ้ำกัน: {id}");

        errors.AddRange(HotkeyUtil.ValidateAll(s.Hotkeys));

        if (!Core.Settings.AppSettings.IsValidHexColor(s.Overlay.FallbackCardColor)) errors.Add("สีการ์ดสำรองต้องอยู่ในรูปแบบ #RRGGBB");
        if (!Core.Settings.AppSettings.IsValidHexColor(s.Overlay.TextColor)) errors.Add("สีตัวอักษรต้องอยู่ในรูปแบบ #RRGGBB");

        return errors;
    }

    /// <summary>Non-blocking readiness warnings: the settings are saved fine, but translating will not work yet
    /// until these are fixed (e.g. the default provider has no model or no API key).</summary>
    public List<string> Warnings()
    {
        var warnings = new List<string>();
        var s = Settings;

        var tp = s.Providers.FirstOrDefault(p => p.IsDefaultText);
        if (tp is null)
        {
            warnings.Add("ยังไม่ได้เลือกผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ (หน้าผู้ให้บริการ AI)");
        }
        else if (!tp.Enabled)
        {
            warnings.Add($"ผู้ให้บริการเริ่มต้น \"{tp.Name}\" ถูกปิดใช้งานอยู่");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(tp.Model))
                warnings.Add($"ยังไม่ได้เลือกโมเดลของผู้ให้บริการเริ่มต้น \"{tp.Name}\" — ถ้าไม่ได้ใช้ \"{tp.Name}\" ให้เลือกโมเดลของผู้ให้บริการที่ต้องการ ระบบจะตั้งเป็นค่าเริ่มต้นให้เอง");
            if (NeedsApiKey(tp) && !Secrets.Has(tp.SecretKey))
                warnings.Add($"ยังไม่ได้ใส่ API Key ของ \"{tp.Name}\"");
        }

        if (s.Engine.Mode == EngineSettings.ModeVision)
        {
            var vp = s.Providers.FirstOrDefault(p => p.IsDefaultVision);
            if (vp is null) warnings.Add("โหมด Vision LLM แต่ยังไม่ได้เลือกผู้ให้บริการเริ่มต้นสำหรับ Vision");
            else if (!vp.Enabled) warnings.Add($"ผู้ให้บริการ Vision เริ่มต้น \"{vp.Name}\" ถูกปิดใช้งานอยู่");
            else if (string.IsNullOrWhiteSpace(vp.EffectiveVisionModel)) warnings.Add($"ยังไม่ได้เลือกโมเดล Vision ของ \"{vp.Name}\"");
        }

        return warnings;
    }

    public bool Save(out List<string> errors, out List<string> warnings)
    {
        errors = Validate();
        warnings = errors.Count == 0 ? Warnings() : new List<string>();
        if (errors.Count > 0) return false;
        SettingsStore.Save(_settingsPath, Settings);
        Secrets.Save();
        IsDirty = false;
        LastSavedAt = DateTime.Now;
        DirtyChanged?.Invoke();
        Saved?.Invoke();
        return true;
    }

    /// <summary>Remote providers (not localhost/loopback) normally need an API key.</summary>
    private static bool NeedsApiKey(ProviderConfig p) =>
        Uri.TryCreate((p.BaseUrl ?? "").Trim(), UriKind.Absolute, out var u) && !u.IsLoopback;

    /// <summary>Drops unsaved changes and reloads settings + secrets from disk.</summary>
    public void DiscardChanges()
    {
        Settings = SettingsStore.Load(_settingsPath);
        Settings.Normalize();
        Secrets.Load();
        IsDirty = false;
        DirtyChanged?.Invoke();
        Reloaded?.Invoke();
    }

    public void ResetAll()
    {
        Settings = Core.Settings.AppSettings.CreateDefault();
        Secrets.Clear();
        IsDirty = true;
        DirtyChanged?.Invoke();
        Reloaded?.Invoke();
    }

    private static bool IsValidHttpUrl(string? url) =>
        Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
}
