namespace MokLingo.Core.Settings;

/// <summary>Normalizes and validates global hotkey strings like "Ctrl+Alt+T" (modifiers in Ctrl, Alt, Shift, Win order).</summary>
public static class HotkeyUtil
{
    public static readonly string[] ModifierOrder = { "Ctrl", "Alt", "Shift", "Win" };

    private static readonly Dictionary<string, string> ModifierAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = "Ctrl",
        ["control"] = "Ctrl",
        ["alt"] = "Alt",
        ["shift"] = "Shift",
        ["win"] = "Win",
        ["windows"] = "Win",
        ["meta"] = "Win",
    };

    private static readonly string[] NamedKeys =
    {
        "PrintScreen", "Pause", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
        "Up", "Down", "Left", "Right", "Tab", "Space", "Enter", "Backspace", "Escape",
    };

    public static bool TryNormalize(string? input, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        if (string.IsNullOrWhiteSpace(input))
        {
            error = "ปุ่มลัดว่างอยู่";
            return false;
        }

        var parts = input.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count < 2)
        {
            error = "ต้องมีปุ่มปรับ (Ctrl/Alt/Shift/Win) อย่างน้อย 1 ปุ่ม ตามด้วยปุ่มหลัก เช่น Ctrl+Alt+T";
            return false;
        }

        string key = parts[^1];
        parts.RemoveAt(parts.Count - 1);

        var mods = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in parts)
        {
            if (!ModifierAliases.TryGetValue(m.Trim(), out var canon))
            {
                error = $"ไม่รู้จักปุ่มปรับ \"{m}\" (ใช้ Ctrl, Alt, Shift, Win)";
                return false;
            }
            mods.Add(canon);
        }
        if (mods.Count == 0)
        {
            error = "ต้องมีปุ่มปรับอย่างน้อย 1 ปุ่ม";
            return false;
        }

        string keyCanon;
        key = key.Trim();
        if (key.Length == 1 && IsAsciiLetterOrDigit(key[0]))
        {
            keyCanon = key.ToUpperInvariant();
        }
        else if (key.Length >= 2 && (key[0] == 'F' || key[0] == 'f') && int.TryParse(key[1..], out var fn) && fn >= 1 && fn <= 12)
        {
            keyCanon = "F" + fn;
        }
        else
        {
            var named = NamedKeys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (named is null)
            {
                error = $"ไม่รู้จักปุ่มหลัก \"{key}\" (ใช้ A–Z, 0–9, F1–F12 หรือชื่อเช่น PrintScreen, Insert, Home, End, Delete, PageUp, PageDown)";
                return false;
            }
            keyCanon = named;
        }

        normalized = string.Join("+", ModifierOrder.Where(mods.Contains).Append(keyCanon));
        return true;
    }

    // Must match HotkeyManager.TryParse's virtual-key support (A-Z, 0-9 only): a key that validates here
    // must actually register with RegisterHotKey.
    private static bool IsAsciiLetterOrDigit(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9';

    /// <summary>Checks every hotkey in the settings: normalizes valid ones in place, returns error messages for invalid/duplicate ones.</summary>
    public static List<string> ValidateAll(HotkeySettings hotkeys)
    {
        var errors = new List<string>();
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var fields = new (string Label, Func<string> Get, Action<string> Set)[]
        {
            ("เปิด/ปิดแปลอัตโนมัติ", () => hotkeys.ToggleAuto, v => hotkeys.ToggleAuto = v),
            ("แปลทันที", () => hotkeys.TranslateNow, v => hotkeys.TranslateNow = v),
            ("Vision once", () => hotkeys.VisionOnce, v => hotkeys.VisionOnce = v),
            ("เปิด/ปิด Inspector", () => hotkeys.ToggleInspector, v => hotkeys.ToggleInspector = v),
            ("ซ่อน/แสดง overlay", () => hotkeys.ToggleOverlay, v => hotkeys.ToggleOverlay = v),
        };

        foreach (var (label, get, set) in fields)
        {
            var raw = get();
            if (!TryNormalize(raw, out var norm, out var err))
            {
                errors.Add($"ปุ่มลัด \"{label}\": {err}");
                continue;
            }
            if (seen.TryGetValue(norm, out var other))
            {
                errors.Add($"ปุ่มลัด \"{label}\" ใช้ {norm} ซ้ำกับ \"{other}\"");
                continue;
            }
            seen[norm] = label;
            set(norm);
        }
        return errors;
    }
}
