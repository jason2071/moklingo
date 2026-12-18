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

    public event Action<EngineStatus>? StatusChanged;
    public event Action<IReadOnlyList<TranslatedBlock>>? BlocksChanged;
    public event Action? InspectorToggleRequested;

    public EngineHost(SettingsSession session)
    {
        _session = session;
        _hotkeys = new HotkeyManager(OnHotkey, msg => AppLog.Info(msg));
        _hotkeys.RegistrationFailed += msg => AppLog.Warn(msg);
        _hotkeys.RegisterAll(session.Settings.Hotkeys);
        _session.HotkeyWarning = _hotkeys.LastError;
        _session.Saved += OnSettingsSaved;
        _session.Reloaded += OnSettingsReloaded;
    }

    public string DefaultTargetExe => _session.Settings.General.LastTargetExe;

    public IReadOnlyList<WindowInfo> ListTargets() => WindowFinder.ListVisible();

    /// <summary>Clears the SQLite translation cache and restarts a running engine so its in-memory fuzzy index is fresh.</summary>
    public (bool Ok, string? Error) ClearCache()
    {
        try
        {
            if (_cache is not null) _cache.Clear();
            else
            {
                using var cache = new TranslationCache(AppPaths.CacheFile);
                cache.Clear();
            }
            AppLog.Info("[cache] cleared by user");
        }
        catch (Exception ex)
        {
            AppLog.Error("ClearCache failed", ex);
            return (false, ex.Message);
        }

        if (_engine is not null && _lastTarget is not null)
        {
            var (ok, error) = StartEngine(_lastTarget);
            if (!ok) AppLog.Warn("[host] engine restart after cache clear failed: " + error);
            return (ok, error);
        }
        return (true, null);
    }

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
        _session.HotkeyWarning = _hotkeys.LastError;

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
        _session.HotkeyWarning = _hotkeys.LastError;
    }

    // ------------------------------------------------------------------ engine lifecycle

    public (bool Ok, string? Error) StartEngine(WindowInfo target)
    {
        if (_disposed) return (false, "แอปกำลังจะปิด");

        var snapshot = CloneSettings(_session.Settings);
        var secrets = _session.Secrets.Snapshot();
        string SecretLookup(string key) => secrets.TryGetValue(key, out var v) ? v : "";

        bool hadEngine = _engine is not null;
        string? validationError = ValidateStartup(snapshot);
        if (validationError is not null)
        {
            if (hadEngine)
            {
                // The old engine is running with the previous settings. Stop it and publish the error so the
                // Inspector does not keep showing a stale "running" state with no engine behind it.
                StopEngineInternal(publish: false);
                PublishStopped("เริ่มแปลไม่สำเร็จ: " + validationError, isError: true);
            }
            return (false, validationError);
        }

        StopEngineInternal(publish: false);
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
            if (hadEngine) PublishStopped("เริ่มแปลไม่สำเร็จ: " + ex.Message, isError: true);
            return (false, ex.Message);
        }

        _engine = engine;
        _lastTarget = target;
        AppLog.Info($"[host] engine started target={target.ExeName} ({target.Title})");
        return (true, null);
    }

    /// <summary>Validation done before touching the running engine. Returns an error message, or null when ready.</summary>
    private static string? ValidateStartup(AppSettings snapshot)
    {
        var mode = snapshot.Engine.Mode;
        if (mode == EngineSettings.ModeVision)
        {
            var vp = snapshot.Providers.FirstOrDefault(p => p.IsDefaultVision && p.Enabled)
                     ?? snapshot.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
            if (vp is null) return "ยังไม่ได้ตั้งค่าผู้ให้บริการสำหรับ Vision (หน้าผู้ให้บริการ AI)";
            if (string.IsNullOrWhiteSpace(vp.EffectiveVisionModel)) return $"ยังไม่ได้เลือกโมเดล Vision ของ \"{vp.Name}\" (หน้าผู้ให้บริการ AI)";
            return null;
        }
        var tp = snapshot.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
        if (tp is null) return "ยังไม่ได้เลือกผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ (หน้าผู้ให้บริการ AI)";
        if (string.IsNullOrWhiteSpace(tp.Model))
            return $"ยังไม่ได้เลือกโมเดลของผู้ให้บริการเริ่มต้น \"{tp.Name}\" — เปิดหน้าตั้งค่า → ผู้ให้บริการ AI แล้วกด \"ทดสอบ & ดึงรายการโมเดล\"";
        return null;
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

    private void PublishStopped(string message, bool isError = false)
    {
        var b = LastStatus ?? new EngineStatus(false, true, true, _lastTarget?.ExeName ?? "", _lastTarget?.Title ?? "",
            _session.Settings.Engine.Mode, "", false, 0, 0, 0, 0, 0, "");
        var st = b with { Running = false, Message = message, IsError = isError, BlockCount = 0 };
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
