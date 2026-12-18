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

    public event Action? DirtyChanged;
    public event Action? Reloaded;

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

    /// <summary>Validates and normalizes the working copy. Returns error messages (empty list = OK).</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        var s = Settings;

        if (s.Providers.Count == 0) errors.Add("ต้องมีผู้ให้บริการ AI อย่างน้อย 1 รายการ");
        foreach (var p in s.Providers)
        {
            var label = string.IsNullOrWhiteSpace(p.Name) ? (string.IsNullOrWhiteSpace(p.Id) ? "(ไม่มีชื่อ)" : p.Id) : p.Name;
            if (!IsValidHttpUrl(p.BaseUrl)) errors.Add($"Base URL ของ \"{label}\" ไม่ถูกต้อง (ต้องขึ้นต้นด้วย http:// หรือ https://)");
            if (string.IsNullOrWhiteSpace(p.Id)) errors.Add($"ผู้ให้บริการ \"{label}\" ไม่มี id");
        }
        var dupIds = s.Providers.GroupBy(p => p.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var id in dupIds) errors.Add($"มีผู้ให้บริการที่ใช้ id ซ้ำกัน: {id}");

        var defText = s.Providers.FirstOrDefault(p => p.IsDefaultText);
        if (defText is null) errors.Add("ต้องเลือกผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ (หน้าผู้ให้บริการ AI)");
        else if (!defText.Enabled) errors.Add($"ผู้ให้บริการเริ่มต้น \"{defText.Name}\" ถูกปิดใช้งานอยู่");
        else if (string.IsNullOrWhiteSpace(defText.Model)) errors.Add($"ยังไม่ได้ระบุโมเดลของ \"{defText.Name}\" — กด \"ทดสอบ & ดึงรายการโมเดล\" แล้วเลือกโมเดล");

        if (s.Engine.Mode == EngineSettings.ModeVision)
        {
            var defVision = s.Providers.FirstOrDefault(p => p.IsDefaultVision);
            if (defVision is null) errors.Add("โหมด Vision LLM ต้องเลือกผู้ให้บริการเริ่มต้นสำหรับ Vision");
            else if (!defVision.Enabled) errors.Add($"ผู้ให้บริการ Vision เริ่มต้น \"{defVision.Name}\" ถูกปิดใช้งานอยู่");
        }
        else if (s.DefaultTextProvider is null)
        {
            errors.Add("โหมดที่เลือกต้องใช้ผู้ให้บริการข้อความที่เปิดใช้งาน (ตั้งค่าเริ่มต้นในหน้าผู้ให้บริการ AI)");
        }

        errors.AddRange(HotkeyUtil.ValidateAll(s.Hotkeys));

        if (!Core.Settings.AppSettings.IsValidHexColor(s.Overlay.FallbackCardColor)) errors.Add("สีการ์ดสำรองต้องอยู่ในรูปแบบ #RRGGBB");
        if (!Core.Settings.AppSettings.IsValidHexColor(s.Overlay.TextColor)) errors.Add("สีตัวอักษรต้องอยู่ในรูปแบบ #RRGGBB");

        return errors;
    }

    public bool Save(out List<string> errors)
    {
        errors = Validate();
        if (errors.Count > 0) return false;
        SettingsStore.Save(_settingsPath, Settings);
        Secrets.Save();
        IsDirty = false;
        LastSavedAt = DateTime.Now;
        DirtyChanged?.Invoke();
        return true;
    }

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
