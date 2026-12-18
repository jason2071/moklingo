using System.Runtime.InteropServices;
using System.Windows.Interop;
using MokLingo.App.Interop;
using MokLingo.Core.Settings;

namespace MokLingo.App.Engine;

public enum HotkeyAction
{
    ToggleAuto,
    TranslateNow,
    VisionOnce,
    ToggleInspector,
    ToggleOverlay,
}

/// <summary>
/// Registers the global hotkeys from the settings (RegisterHotKey on a message-only window) and raises
/// <see cref="Pressed"/> on the UI thread. Hotkeys are re-registered whenever the settings are saved/reloaded.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;

    private readonly HwndSource _source;
    private readonly Dictionary<int, HotkeyAction> _actions = new();
    private readonly List<(string Label, HotkeyAction Action)> _registered = new();
    private readonly Action<HotkeyAction> _onPressed;
    private readonly Action<string> _log;
    private int _nextId = 0x4D30; // arbitrary base so ids don't clash with anything else
    private bool _disposed;

    public event Action<string>? RegistrationFailed;

    /// <summary>Last failure (invalid/conflicting/unregisterable) from the most recent RegisterAll call.</summary>
    public string LastError { get; private set; } = "";

    public HotkeyManager(Action<HotkeyAction> onPressed, Action<string> log)
    {
        _onPressed = onPressed;
        _log = log;
        var p = new HwndSourceParameters("MokLingoHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE: message-only window, never visible
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>(Re)registers all hotkeys from the settings. Invalid / conflicting ones are reported via RegistrationFailed.</summary>
    public void RegisterAll(HotkeySettings keys)
    {
        LastError = "";
        UnregisterAll();
        var map = new (string Label, string Combo, HotkeyAction Action)[]
        {
            ("เปิด/ปิดแปลอัตโนมัติ", keys.ToggleAuto, HotkeyAction.ToggleAuto),
            ("แปลทันที", keys.TranslateNow, HotkeyAction.TranslateNow),
            ("Vision once", keys.VisionOnce, HotkeyAction.VisionOnce),
            ("เปิด/ปิด Inspector", keys.ToggleInspector, HotkeyAction.ToggleInspector),
            ("ซ่อน/แสดง overlay", keys.ToggleOverlay, HotkeyAction.ToggleOverlay),
        };

        foreach (var (label, combo, action) in map)
        {
            if (!HotkeyUtil.TryNormalize(combo, out var normalized, out var normError))
            {
                var bad = $"ปุ่มลัด \"{label}\" ({combo}) ใช้ไม่ได้: {normError}";
                LastError = string.IsNullOrEmpty(LastError) ? bad : LastError + " | " + bad;
                _log("[hotkey] " + bad);
                RegistrationFailed?.Invoke(bad);
                continue;
            }
            if (!TryParse(normalized, out var mods, out var vk))
            {
                var bad = $"ปุ่มลัด \"{label}\" ({normalized}) ไม่รองรับโดย Windows";
                LastError = string.IsNullOrEmpty(LastError) ? bad : LastError + " | " + bad;
                _log("[hotkey] " + bad);
                RegistrationFailed?.Invoke(bad);
                continue;
            }

            int id = _nextId++;
            if (Native.RegisterHotKey(_source.Handle, id, mods, vk))
            {
                _actions[id] = action;
                _registered.Add((label, action));
                _log($"[hotkey] registered {label} = {normalized}");
            }
            else
            {
                var msg = $"ปุ่มลัด \"{label}\" ({normalized}) ใช้ไม่ได้ — อาจถูกโปรแกรมอื่นใช้อยู่";
                LastError = string.IsNullOrEmpty(LastError) ? msg : LastError + " | " + msg;
                _log("[hotkey] " + msg);
                RegistrationFailed?.Invoke(msg);
            }
        }
    }

    private void UnregisterAll()
    {
        foreach (var id in _actions.Keys)
        {
            try { Native.UnregisterHotKey(_source.Handle, id); } catch { /* ignore */ }
        }
        _actions.Clear();
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            try { _onPressed(action); } catch (Exception ex) { _log("[hotkey] handler error: " + ex.Message); }
        }
        return IntPtr.Zero;
    }

    /// <summary>Parses a normalized hotkey ("Ctrl+Alt+T") into RegisterHotKey modifiers (MOD_*) and a virtual-key code.</summary>
    public static bool TryParse(string normalized, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (!HotkeyUtil.TryNormalize(normalized, out var norm, out _)) return false;
        var parts = norm.Split('+');
        foreach (var part in parts[..^1])
        {
            modifiers |= part switch
            {
                "Alt" => 0x0001u,
                "Ctrl" => 0x0002u,
                "Shift" => 0x0004u,
                "Win" => 0x0008u,
                _ => 0u,
            };
        }
        var key = parts[^1];
        if (key.Length == 1)
        {
            char c = key[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') vk = c;
        }
        else if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key[1..], out var fn) && fn is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + fn - 1);
        }
        else
        {
            vk = key switch
            {
                "PrintScreen" => 0x2C,
                "Pause" => 0x13,
                "Insert" => 0x2D,
                "Delete" => 0x2E,
                "Home" => 0x24,
                "End" => 0x23,
                "PageUp" => 0x21,
                "PageDown" => 0x22,
                "Up" => 0x26,
                "Down" => 0x28,
                "Left" => 0x25,
                "Right" => 0x27,
                "Tab" => 0x09,
                "Space" => 0x20,
                "Enter" => 0x0D,
                "Backspace" => 0x08,
                "Escape" => 0x1B,
                _ => 0,
            };
        }
        return vk != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        try { _source.RemoveHook(WndProc); } catch { /* ignore */ }
        try { _source.Dispose(); } catch { /* ignore */ }
    }
}
