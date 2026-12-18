using MokLingo.App.Interop;
using MokLingo.App.Overlay;
using MokLingo.App.Services;
using MokLingo.Core;
using MokLingo.Core.Settings;
using MokLingo.Core.Translation;

namespace MokLingo.App.Engine;

/// <summary>
/// Owns the running translation engine, the click-through overlay window, the global hotkeys and the cache.
/// Bridges the settings UI (SettingsSession) with the engine: saving settings restarts a running engine with
/// the new values; hotkeys are re-registered on every save/reload.
/// </summary>
public sealed class EngineHost : IDisposable
{
    private readonly SettingsSession _session;
    private readonly HotkeyManager _hotkeys;
    private OverlayWindow? _overlay;
    private TranslationEngine? _engine;
    private TranslationCache? _cache;
    private WindowInfo? _lastTarget;
    private bool _disposed;

    public EngineStatus? LastStatus { get; private set; }
    public IReadOnlyList<TranslatedBlock> LastBlocks { get; private set; } = Array.Empty<TranslatedBlock>();
    public string LastHotkeyWarning { get; private set; } = "";

    public event Action<EngineStatus>? StatusChanged;
    public event Action<IReadOnlyList<TranslatedBlock>>? BlocksChanged;
    public event Action? InspectorToggleRequested;

    public EngineHost(SettingsSession session)
    {
        _session = session;
        _hotkeys = new HotkeyManager(OnHotkey, msg => AppLog.Info(msg));
        _hotkeys.RegistrationFailed += msg =>
        {
            LastHotkeyWarning = msg;
            AppLog.Warn(msg);
        };
        _hotkeys.RegisterAll(session.Settings.Hotkeys);
        _session.Saved += OnSettingsSaved;
        _session.Reloaded += OnSettingsReloaded;
    }

    public string DefaultTargetExe => _session.Settings.General.LastTargetExe;

    public IReadOnlyList<WindowInfo> ListTargets() => WindowFinder.ListVisible();

    public IReadOnlyList<string> RegisteredHotkeys() => _hotkeys.RegisteredCombos(_session.Settings.Hotkeys);

    // ------------------------------------------------------------------ hotkeys

    private void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleAuto: _engine?.ToggleAuto(); break;
            case HotkeyAction.TranslateNow: _engine?.TranslateNow(); break;
            case HotkeyAction.VisionOnce: _engine?.VisionOnce(); break;
            case HotkeyAction.ToggleInspector: InspectorToggleRequested?.Invoke(); break;
            case HotkeyAction.ToggleOverlay: _engine?.ToggleOverlay(); break;
        }
    }

    private void OnSettingsSaved()
    {
        try { _hotkeys.RegisterAll(_session.Settings.Hotkeys); }
        catch (Exception ex) { AppLog.Warn("hotkey reload failed: " + ex.Message); }

        if (_engine is not null && _lastTarget is not null)
        {
            AppLog.Info("[host] settings saved while engine is running → restart engine");
            var target = _lastTarget;
            var (ok, error) = StartEngine(target);
            if (!ok) AppLog.Warn("[host] engine restart failed: " + error);
        }
    }

    private void OnSettingsReloaded()
    {
        try { _hotkeys.RegisterAll(_session.Settings.Hotkeys); }
        catch (Exception ex) { AppLog.Warn("hotkey reload failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------ engine lifecycle

    public (bool Ok, string? Error) StartEngine(WindowInfo target)
    {
        if (_disposed) return (false, "แอปกำลังจะปิด");
        StopEngineInternal(publish: false);

        var snapshot = CloneSettings(_session.Settings);
        var secrets = _session.Secrets.Snapshot();
        string SecretLookup(string key) => secrets.TryGetValue(key, out var v) ? v : "";

        var mode = snapshot.Engine.Mode;
        if (mode == EngineSettings.ModeVision)
        {
            var vp = snapshot.Providers.FirstOrDefault(p => p.IsDefaultVision && p.Enabled)
                     ?? snapshot.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
            if (vp is null) return (false, "ยังไม่ได้ตั้งค่าผู้ให้บริการสำหรับ Vision (หน้าผู้ให้บริการ AI)");
            if (string.IsNullOrWhiteSpace(vp.EffectiveVisionModel)) return (false, $"ยังไม่ได้เลือกโมเดล Vision ของ \"{vp.Name}\" (หน้าผู้ให้บริการ AI)");
        }
        else
        {
            var tp = snapshot.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
            if (tp is null) return (false, "ยังไม่ได้เลือกผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ (หน้าผู้ให้บริการ AI)");
            if (string.IsNullOrWhiteSpace(tp.Model))
                return (false, $"ยังไม่ได้เลือกโมเดลของผู้ให้บริการเริ่มต้น \"{tp.Name}\" — เปิดหน้าตั้งค่า → ผู้ให้บริการ AI แล้วกด \"ทดสอบ & ดึงรายการโมเดล\"");
        }

        RememberTarget(target);

        TranslationEngine? engine = null;
        try
        {
            var overlay = EnsureOverlay();
            _cache ??= new TranslationCache(AppPaths.CacheFile);
            engine = new TranslationEngine(snapshot, SecretLookup, target, overlay, _cache, msg => AppLog.Info(msg));
            engine.StatusChanged += OnEngineStatus;
            engine.BlocksChanged += OnEngineBlocks;
            engine.Start();
        }
        catch (Exception ex)
        {
            AppLog.Error("StartEngine failed", ex);
            try { engine?.Dispose(); } catch { /* ignore */ }
            return (false, ex.Message);
        }

        _engine = engine;
        _lastTarget = target;
        AppLog.Info($"[host] engine started target={target.ExeName} ({target.Title})");
        return (true, null);
    }

    public void StopEngine()
    {
        if (_engine is null) return;
        AppLog.Info("[host] engine stop requested");
        StopEngineInternal(publish: true, stopMessage: "หยุดแล้ว");
    }

    private void StopEngineInternal(bool publish, string? stopMessage = null)
    {
        var e = _engine;
        _engine = null;
        if (e is null) return;
        e.StatusChanged -= OnEngineStatus;
        e.BlocksChanged -= OnEngineBlocks;
        try { e.Stop(stopMessage ?? "หยุดแล้ว"); } catch { /* ignore */ }
        try { e.Dispose(); } catch { /* ignore */ }
        if (publish) PublishStopped(stopMessage ?? "หยุดแล้ว");
    }

    private void OnEngineStatus(EngineStatus st)
    {
        LastStatus = st;
        StatusChanged?.Invoke(st);
        if (!st.Running && _engine is not null)
        {
            // The engine stopped itself (target window closed / capture stopped): clean up without overriding its message.
            StopEngineInternal(publish: false);
        }
    }

    private void OnEngineBlocks(IReadOnlyList<TranslatedBlock> blocks)
    {
        LastBlocks = blocks;
        BlocksChanged?.Invoke(blocks);
    }

    private void PublishStopped(string message)
    {
        var b = LastStatus ?? new EngineStatus(false, true, true, _lastTarget?.ExeName ?? "", _lastTarget?.Title ?? "",
            _session.Settings.Engine.Mode, "", false, 0, 0, 0, 0, 0, "");
        var st = b with { Running = false, Message = message, IsError = false, BlockCount = 0 };
        LastStatus = st;
        LastBlocks = Array.Empty<TranslatedBlock>();
        BlocksChanged?.Invoke(LastBlocks);
        StatusChanged?.Invoke(st);
    }

    public void TranslateNow() => _engine?.TranslateNow();
    public void VisionOnce() => _engine?.VisionOnce();
    public void SetAuto(bool on) => _engine?.SetAuto(on);
    public void SetOverlayVisible(bool on) => _engine?.SetOverlayVisible(on);

    // ------------------------------------------------------------------ helpers

    private OverlayWindow EnsureOverlay()
    {
        if (_overlay is not null) return _overlay;
        var w = new OverlayWindow();
        w.Show(); // starts hidden off-screen (-5000,-5000); Follow() positions it over the target while running
        _overlay = w;
        return w;
    }

    private void RememberTarget(WindowInfo target)
    {
        var g = _session.Settings.General;
        if (string.Equals(g.LastTargetExe, target.ExeName, StringComparison.OrdinalIgnoreCase)) return;
        g.LastTargetExe = target.ExeName;
        if (!_session.IsDirty)
        {
            try { SettingsStore.Save(AppPaths.SettingsFile, _session.Settings); }
            catch (Exception ex) { AppLog.Warn("remember target failed: " + ex.Message); }
        }
    }

    private static AppSettings CloneSettings(AppSettings s)
    {
        var json = SettingsStore.Serialize(s);
        return SettingsStore.Deserialize(json) ?? AppSettings.CreateDefault();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session.Saved -= OnSettingsSaved;
        _session.Reloaded -= OnSettingsReloaded;
        StopEngineInternal(publish: false);
        try { _hotkeys.Dispose(); } catch { /* ignore */ }
        try { _overlay?.Close(); } catch { /* ignore */ }
        _overlay = null;
        try { _cache?.Dispose(); } catch { /* ignore */ }
        _cache = null;
    }
}
