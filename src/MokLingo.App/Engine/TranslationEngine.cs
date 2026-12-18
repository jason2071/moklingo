using System.Diagnostics;
using System.Windows.Threading;
using MokLingo.App.Capture;
using MokLingo.App.Interop;
using MokLingo.App.Ocr;
using MokLingo.App.Overlay;
using MokLingo.App.Rendering;
using MokLingo.App.Translation;
using MokLingo.Core.Capture;
using MokLingo.Core.Settings;
using MokLingo.Core.Text;
using MokLingo.Core.Translation;
using Windows.Media.Ocr;

namespace MokLingo.App.Engine;

public sealed record EngineStatus(
    bool Running,
    bool Auto,
    bool OverlayVisible,
    string TargetExe,
    string TargetTitle,
    string Mode,
    string Message,
    bool IsError,
    long OcrMs,
    long LlmMs,
    int CacheHits,
    int LlmCalls,
    int BlockCount,
    string Provider);

/// <summary>
/// The in-app translation engine (M2–M5): WGC capture -> change detection (activity gate + fast path + persistent
/// focus) -> debounce -> OCR (Windows.Media.Ocr) -> OCR filter -> text hash gate -> cache + batched LLM (glossary)
/// -> overlay cards. Modes: hybrid (OCR + text LLM, optional Vision fallback), ocr+llm, vision.
/// Threads: WGC callback thread samples frames; a dedicated STA worker runs OCR/LLM; a UI DispatcherTimer follows the
/// target window and shows/hides the overlay (foreground rule).
/// </summary>
public sealed class TranslationEngine : IDisposable
{
    private readonly AppSettings _s;
    private readonly Func<string, string> _secret;
    private readonly TranslationCache _cache;
    private readonly Action<string> _log;
    private readonly OverlayWindow _overlay;
    private readonly WindowInfo _targetInfo;
    private readonly IntPtr _target;
    private readonly string _exe;
    private readonly string _title;
    private readonly Dispatcher _ui;

    private WgcCapture? _capture;
    private OcrEngine? _ocr;
    private TranslationService? _service;
    private Thread? _worker;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _signal = new(0);
    private DispatcherTimer? _timer;

    private readonly object _gate = new();
    private FrameSnapshot? _pending;
    private int _pendingForce;
    private bool _signaled;

    // WGC-thread state
    private byte[]? _prevThumb;
    private byte[]? _refThumb;
    private readonly int[] _stableCounts = new int[FrameDiff.ThumbCount];
    private long _lastSampleMs;
    private double _nextPollAllowedMs;
    private int _forceRequest; // 0 none, 1 translate now, 2 vision once (set from UI, consumed at the next sample)
    private int _lastFrameW, _lastFrameH;
    private int _unchangedStreak; // updated by worker, read by WGC thread (backoff when text stays the same)

    // state
    private volatile bool _stop;
    private volatile bool _auto = true;
    private volatile bool _showOverlay = true;
    private volatile bool _running;
    private string _lastScreenHash = "";
    private HashSet<string> _prevKeys = new(StringComparer.Ordinal);        // cache keys seen in the previous OCR pass
    private HashSet<string> _pendingConfirm = new(StringComparer.Ordinal);  // misses waiting to be seen a second time
    private int _confirmRequest;                                            // worker -> WGC thread: run one more OCR pass soon
    private IReadOnlyList<TranslatedBlock> _blocks = Array.Empty<TranslatedBlock>();
    private byte[]? _lastVisionThumb;
    private long _lastVisionCallMs;

    // stats / status
    private long _ocrMs, _llmMs;
    private int _cacheHits, _llmCalls;
    private string _message = "พร้อม";
    private bool _isError;
    private string _providerInfo = "";
    private int _tickCount;

    public event Action<EngineStatus>? StatusChanged;
    public event Action<IReadOnlyList<TranslatedBlock>>? BlocksChanged;

    public TranslationEngine(AppSettings settings, Func<string, string> secretLookup, WindowInfo target, OverlayWindow overlay, TranslationCache cache, Action<string> log)
    {
        _s = settings;
        _secret = secretLookup;
        _overlay = overlay;
        _cache = cache;
        _log = log;
        _targetInfo = target;
        _target = target.Hwnd;
        _exe = target.ExeName;
        _title = target.Title;
        _ui = Dispatcher.CurrentDispatcher;
    }

    public bool IsRunning => _running;
    public EngineStatus CurrentStatus => BuildStatus();

    // ------------------------------------------------------------------ start / stop

    public void Start()
    {
        if (_running) return;
        _log($"[engine] start target='{_exe}' ({_title}) mode={_s.Engine.Mode} auto={_auto} foregroundOnly={_s.General.HideOverlayWhenNotForeground}");
        _service = new TranslationService(_s, _exe, _secret, _cache, _log);

        if (_s.Engine.Mode != EngineSettings.ModeVision)
        {
            _ocr = WindowsOcrEngine.TryCreate(_s.General.SourceLanguage);
            if (_ocr is null)
                throw new InvalidOperationException($"ไม่พบ OCR สำหรับภาษาต้นทาง \"{_s.General.SourceLanguage}\" ใน Windows — ติดตั้ง language pack หรือใช้โหมด Vision");
            _log($"[ocr] engine created lang={_s.General.SourceLanguage}; available: {WindowsOcrEngine.DescribeLanguages()}");
        }

        _capture = new WgcCapture(_target);
        _log("[capture] " + _capture.InitInfo);
        _capture.FrameArrived += OnFrameData;
        _capture.CaptureClosed += OnCaptureClosed;

        _stop = false;
        _running = true;
        _lastScreenHash = "";
        _prevKeys.Clear();
        _pendingConfirm.Clear();
        Interlocked.Exchange(ref _confirmRequest, 0);
        _blocks = Array.Empty<TranslatedBlock>();
        _lastVisionThumb = null;
        _lastVisionCallMs = 0;
        _prevThumb = null;
        _refThumb = null;
        Array.Clear(_stableCounts);
        _lastSampleMs = 0;
        _nextPollAllowedMs = 0;
        Interlocked.Exchange(ref _unchangedStreak, 0);
        Interlocked.Exchange(ref _forceRequest, 0);
        _lastFrameW = _capture.Width;
        _lastFrameH = _capture.Height;
        _message = "พร้อม — รอข้อความใหม่";
        _isError = false;
        _providerInfo = DescribeProvider();

        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "MokLingo-Translator" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Tick(), _ui);
        _timer.Start();

        RaiseBlocks();
        RaiseStatus();
    }

    public void Stop(string reason = "หยุดแล้ว") => StopCore(reason);

    private void StopCore(string reason)
    {
        if (_stop) return;
        _stop = true;
        _running = false;
        _log("[engine] stop: " + reason);

        try { _timer?.Stop(); } catch { /* ignore */ }
        try { _cts.Cancel(); } catch { /* ignore */ }
        try { _signal.Release(); } catch { /* ignore */ }
        try { _capture?.Dispose(); } catch { /* ignore */ }
        _capture = null;

        _message = reason;
        _isError = false;
        try { _overlay.Follow(_target, false); } catch { /* ignore */ }
        try { _overlay.Clear(); } catch { /* ignore */ }
        _blocks = Array.Empty<TranslatedBlock>();
        RaiseBlocks();
        RaiseStatus();
    }

    // ------------------------------------------------------------------ controls (UI thread)

    public void ToggleAuto() => SetAuto(!_auto);

    public void SetAuto(bool on)
    {
        if (_auto == on) return;
        _auto = on;
        _log("[engine] auto=" + on);
        if (!_running) return;
        _message = on ? "เปิดแปลอัตโนมัติ — รอข้อความใหม่" : "ปิดแปลอัตโนมัติ (กด \"แปลทันที\" หรือปุ่มลัดเมื่อต้องการ)";
        _isError = false;
        RaiseStatus();
    }

    public void TranslateNow()
    {
        if (!_running) return;
        Interlocked.Exchange(ref _forceRequest, 1);
        _log("[engine] translate-now requested");
        SetStatus("แปลทันที — กำลังจับภาพ…");
    }

    public void VisionOnce()
    {
        if (!_running) return;
        Interlocked.Exchange(ref _forceRequest, 2);
        _log("[engine] vision-once requested");
        SetStatus("Vision once — กำลังจับภาพ…");
    }

    public void ToggleOverlay() => SetOverlayVisible(!_showOverlay);

    public void SetOverlayVisible(bool on)
    {
        if (_showOverlay == on) return;
        _showOverlay = on;
        _log("[engine] overlay visible=" + on);
        RaiseStatus();
    }

    // ------------------------------------------------------------------ UI timer: overlay follows the target

    private void Tick()
    {
        if (_stop) return;
        if (!Native.IsWindow(_target))
        {
            StopCore("หน้าต่างเกมถูกปิด");
            return;
        }

        bool fgOk = !_s.General.HideOverlayWhenNotForeground || Native.GetForegroundWindow() == _target;
        _overlay.Follow(_target, _showOverlay && fgOk);

        _tickCount++;
        if (_tickCount % 10 == 0) RaiseStatus();
    }

    // ------------------------------------------------------------------ WGC callback thread

    private void OnCaptureClosed(string reason)
    {
        if (_stop) return;
        _log("[capture] closed: " + reason);
        _ui.BeginInvoke(new Action(() =>
        {
            if (!_stop) StopCore("การจับภาพหยุดลง (" + reason + ")");
        }));
    }

    private void OnFrameData(FrameData fd)
    {
        if (_stop || fd.Width <= 0 || fd.Height <= 0) return;
        long now = fd.TimestampMs;

        if (fd.Width != _lastFrameW || fd.Height != _lastFrameH)
        {
            _lastFrameW = fd.Width;
            _lastFrameH = fd.Height;
            _log($"[capture] frame size changed -> {fd.Width}x{fd.Height}");
            _prevThumb = null;
            _refThumb = null;
            Array.Clear(_stableCounts);
            _lastScreenHash = "";
            _prevKeys.Clear();
            _pendingConfirm.Clear();
            _lastVisionThumb = null;
            _ui.BeginInvoke(new Action(() =>
            {
                if (!_stop) ClearBlocks();
            }));
        }

        double sampleMs = Math.Clamp(_s.Engine.SampleIntervalMs, 100, 2000);
        if (now - _lastSampleMs < sampleMs) return;
        _lastSampleMs = now;

        var thumb = FrameDiff.Thumb(fd.Bgra, fd.Width, fd.Height);
        int force = Interlocked.Exchange(ref _forceRequest, 0);

        bool trigger;
        bool strong = false;
        int streak = Interlocked.CompareExchange(ref _unchangedStreak, 0, 0);
        double pollMs = 1000.0 / Math.Clamp(_s.Engine.OcrPollMaxPerSec, 0.2, 10);
        if (streak >= 3) pollMs = Math.Clamp(_s.Engine.OcrBackoffSec, 0.2, 10) * 1000;

        if (_refThumb is null)
        {
            _refThumb = thumb;
            _prevThumb = thumb;
            trigger = true;
            strong = true;
        }
        else
        {
            var dLo = FrameDiff.Compare(_prevThumb!, thumb, 20);
            var dHi = FrameDiff.Compare(_prevThumb!, thumb, 45);
            _prevThumb = thumb;

            var (_, sHi) = FrameDiff.UpdateStable(_refThumb, thumb, _stableCounts, _s.Engine.StableSamples, 45);

            // fast path: dense high-delta change (full-screen / panel) or persistent focused change
            strong = dHi.FocusMax >= _s.Engine.HiFocusThreshold || sHi >= _s.Engine.HiStableFocusThreshold;

            // activity gate: anything moving -> OCR poll, rate-limited and backed off while the text stays the same
            bool activity = dLo.MeanAbs >= _s.Engine.ActivityMeanAbs || dLo.FocusMax >= 15;
            bool poll = activity && now >= _nextPollAllowedMs;

            trigger = strong || poll;
            if (poll) _nextPollAllowedMs = now + pollMs;
        }

        bool auto = _auto;
        if (!auto && force == 0) Interlocked.Exchange(ref _confirmRequest, 0);

        // "Confirmation poll": the worker saw lines that are not translated yet (OCR flicker / new text) and wants one
        // more OCR pass soon to verify they are stable before calling the LLM. It shares the same rate limit/backoff
        // as normal OCR polls instead of bypassing them (which would loop forever on flickering text).
        int confirm = 0;
        if (force == 0 && auto && Volatile.Read(ref _confirmRequest) != 0 && now >= _nextPollAllowedMs)
        {
            confirm = Interlocked.Exchange(ref _confirmRequest, 0);
            if (confirm != 0) _nextPollAllowedMs = now + pollMs;
        }
        if (force == 0 && (!auto || (!trigger && confirm == 0))) return;

        if (strong || force != 0)
        {
            _refThumb = thumb;
            Array.Clear(_stableCounts);
            Interlocked.Exchange(ref _unchangedStreak, 0);
        }

        var snap = new FrameSnapshot
        {
            Width = fd.Width,
            Height = fd.Height,
            Bgra = fd.Bgra.AsSpan(0, fd.Width * fd.Height * 4).ToArray(),
            TimestampMs = now,
            FrameIndex = fd.Index,
        };
        Post(snap, force);
    }

    private void Post(FrameSnapshot s, int force)
    {
        bool release = false;
        lock (_gate)
        {
            _pending = s;
            if (force != 0) _pendingForce = force;
            if (!_signaled)
            {
                _signaled = true;
                release = true;
            }
        }
        if (release) _signal.Release();
    }

    private bool TryTakePending(out FrameSnapshot? snapshot, out int force)
    {
        lock (_gate)
        {
            _signaled = false;
            snapshot = _pending;
            force = snapshot is null ? 0 : _pendingForce;
            _pending = null;
            _pendingForce = 0;
            return snapshot is not null;
        }
    }

    private bool HasPending
    {
        get { lock (_gate) { return _pending is not null; } }
    }

    // ------------------------------------------------------------------ worker thread (STA)

    private void WorkerLoop()
    {
        while (!_stop)
        {
            try { _signal.Wait(_cts.Token); }
            catch (OperationCanceledException) { break; }
            if (_stop) break;

            FrameSnapshot? snap = null;
            int force = 0;
            var sw = Stopwatch.StartNew();
            int debounceMs = Math.Clamp(_s.Engine.DebounceMs, 0, 2000);

            while (true)
            {
                if (TryTakePending(out var s, out var f))
                {
                    snap = s;
                    force = f;
                }
                if (force != 0 || debounceMs <= 0) break; // manual request: no debounce wait
                Thread.Sleep(debounceMs);
                if (!HasPending || sw.ElapsedMilliseconds > 1600) break;
            }
            if (snap is null) continue;

            try
            {
                ProcessSnapshot(snap, force);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _log("[worker] error: " + ex);
                SetStatus("เกิดข้อผิดพลาด: " + ex.Message, isError: true);
            }
        }
    }

    private void ProcessSnapshot(FrameSnapshot snap, int force)
    {
        if (_stop || _service is null) return;
        if (!_auto && force == 0) return;

        string mode = _s.Engine.Mode;
        if (mode == EngineSettings.ModeVision || force == 2)
        {
            RunVision(snap, manual: force != 0);
            return;
        }

        if (_ocr is null) return;
        SetStatus("กำลังอ่านข้อความ…");
        var sw = Stopwatch.StartNew();
        var rawLines = WindowsOcrEngine.Recognize(_ocr, snap);
        sw.Stop();
        _ocrMs = sw.ElapsedMilliseconds;
        var lines = OcrTextFilter.Clean(rawLines, _s.General.SourceLanguage);

        if (lines.Count == 0)
        {
            _lastScreenHash = "";
            _prevKeys.Clear();
            _pendingConfirm.Clear();
            bool fallback = mode == EngineSettings.ModeHybrid && _s.Engine.AutoVisionFallback && force == 0 && VisionAvailable();
            if (fallback)
            {
                _log($"[ocr] 0 usable lines ({_ocrMs} ms) → auto Vision fallback");
                RunVision(snap, manual: false);
                return;
            }
            Interlocked.Exchange(ref _unchangedStreak, 0);
            _log($"[ocr] {rawLines.Count} raw → 0 usable lines ({_ocrMs} ms)");
            ClearBlocks();
            SetStatus($"ไม่พบข้อความที่แปลได้บนหน้าจอนี้ (OCR {_ocrMs} ms)");
            return;
        }

        // Screen hash over OCR-noise-tolerant keys (case / punctuation / spacing insensitive), so punctuation jitter
        // does not count as a screen change.
        var keys = lines.Select(l => TextNormalizer.CacheKey(l.Text)).ToList();
        string screenHash = TextNormalizer.Sha(string.Join("\n", keys));
        _log($"[ocr] {rawLines.Count} raw → {lines.Count} lines ({_ocrMs} ms) screen={screenHash}");
        if (force == 0 && screenHash == _lastScreenHash && _pendingConfirm.Count == 0)
        {
            Interlocked.Increment(ref _unchangedStreak);
            SetStatus($"ข้อความเดิม — ไม่ต้องแปลใหม่ (OCR {_ocrMs} ms)");
            return;
        }
        _lastScreenHash = screenHash;

        SetStatus("กำลังแปล…");
        // Manual "translate now" (force != 0) skips the confirmation gate. Otherwise only lines that were already present
        // in the previous OCR pass are sent to the LLM; new / flickering lines wait for the next pass (confirm poll).
        IReadOnlySet<string>? confirmedKeys = force != 0 ? null : _prevKeys;
        var roundResult = _service.TranslateRoundAsync(lines, confirmedKeys, _cts.Token).GetAwaiter().GetResult();
        var stats = roundResult.Stats;
        // Status shows the numbers of the latest translation round (cache hits / LLM calls of this screen), not a running total.
        _llmCalls = stats.LlmCalls;
        _llmMs = stats.LlmMs;
        _cacheHits = stats.FromCache;

        _prevKeys = new HashSet<string>(keys.Where(k => k.Length > 0), StringComparer.Ordinal);
        _pendingConfirm = new HashSet<string>(roundResult.UnconfirmedKeys, StringComparer.Ordinal);
        if (_pendingConfirm.Count > 0) Interlocked.Exchange(ref _confirmRequest, 1);
        else Interlocked.Exchange(ref _confirmRequest, 0);

        var blocks = new List<TranslatedBlock>();
        foreach (var t in roundResult.Lines)
        {
            if (t.Line.W <= 0 || t.Line.H <= 0) continue;
            var tr = (t.Translation ?? "").Trim();
            if (tr.Length == 0) continue;
            if (string.Equals(tr, t.Line.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue; // unchanged text (e.g. "Esc")
            var (rgb, _, std, _) = ColorSampler.Ring(snap, t.Line.X, t.Line.Y, t.Line.W, t.Line.H);
            blocks.Add(new TranslatedBlock(
                t.Line.Text, tr,
                t.Line.X - 3, t.Line.Y - 3, t.Line.W + 6, t.Line.H + 6, t.Line.H,
                std <= ColorSampler.MaxRingStd ? rgb : null));
        }
        _log($"[translate] lines={lines.Count} blocks={blocks.Count} exact={roundResult.ExactHits} fuzzy={stats.FuzzyHits} llmCalls={stats.LlmCalls} unconfirmed={roundResult.UnconfirmedLines} missing={stats.Missing} llmMs={stats.LlmMs}");

        if (blocks.Count == 0)
        {
            if (roundResult.UnconfirmedLines > 0)
            {
                // Only flickering / brand-new lines: nothing to show yet, the confirm poll will verify them.
                if (_blocks.Count > 0) ClearBlocks();
                Interlocked.Increment(ref _unchangedStreak);
                SetStatus("รอข้อความนิ่ง…");
                return;
            }
            bool anyTranslated = roundResult.Lines.Any(t => !string.IsNullOrWhiteSpace(t.Translation));
            if (!anyTranslated)
            {
                SetStatus("แปลไม่สำเร็จ — ตรวจผู้ให้บริการ/คีย์ API (ดู log)", isError: true);
                return;
            }
            ClearBlocks();
            SetStatus("ไม่มีข้อความใหม่ที่ต้องวาด");
            return;
        }

        // OCR character jitter on animated backgrounds changes the raw screen hash even when every line resolves
        // to the same translations. Don't repaint or reset the backoff streak in that case.
        bool sameBlocks = force == 0 && BlocksEquivalent(_blocks, blocks);
        if (sameBlocks)
        {
            Interlocked.Increment(ref _unchangedStreak);
            SetStatus(_pendingConfirm.Count > 0 ? "รอข้อความนิ่ง…" : $"ข้อความเดิม — ไม่ต้องแปลใหม่ (OCR {_ocrMs} ms)");
            return;
        }

        Interlocked.Exchange(ref _unchangedStreak, 0);
        _blocks = blocks;
        RaiseBlocks();
        PushOverlay(snap.Width, snap.Height);
        var parts = new List<string> { $"แปลแล้ว {blocks.Count} จุด" };
        if (stats.LlmCalls > 0) parts.Add($"LLM {stats.LlmCalls} คำขอ");
        if (stats.FromCache > 0) parts.Add($"cache {stats.FromCache}");
        SetStatus(string.Join(" · ", parts));
    }

    private static bool BlocksEquivalent(IReadOnlyList<TranslatedBlock> a, IReadOnlyList<TranslatedBlock> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i];
            var y = b[i];
            // OCR bounding boxes jitter by a few pixels on animated backgrounds; treat that as the same card.
            if (!string.Equals(x.Source, y.Source, StringComparison.Ordinal)
                || !string.Equals(x.Translation, y.Translation, StringComparison.Ordinal)
                || Math.Abs(x.X - y.X) > 8 || Math.Abs(x.Y - y.Y) > 8
                || Math.Abs(x.W - y.W) > 8 || Math.Abs(x.H - y.H) > 8
                || Math.Abs(x.GlyphH - y.GlyphH) > 8) return false;
        }
        return true;
    }

    private void RunVision(FrameSnapshot snap, bool manual)
    {
        if (_service is null) return;
        if (!VisionAvailable())
        {
            SetStatus(manual ? "ยังไม่ได้ตั้งค่าผู้ให้บริการ/โมเดล Vision (หน้าผู้ให้บริการ AI)" : "OCR ไม่พบข้อความ และยังไม่ได้ตั้งค่า Vision", isError: true);
            return;
        }

        // Vision is expensive: an unchanged/near-unchanged image (water animation) must not call the provider again.
        var thumb = FrameDiff.Thumb(snap.Bgra, snap.Width, snap.Height);
        if (!manual && _lastVisionThumb is not null)
        {
            var d = FrameDiff.Compare(_lastVisionThumb, thumb, 20);
            long minGapMs = (long)(Math.Clamp(_s.Engine.OcrBackoffSec, 0.2, 10) * 1000);
            int minFocus = Math.Min(_s.Engine.HiFocusThreshold, 40); // ~12% of one focus window
            if (d.FocusMax < minFocus || Environment.TickCount64 - _lastVisionCallMs < minGapMs)
            {
                Interlocked.Increment(ref _unchangedStreak);
                SetStatus("ภาพเดิม — ไม่ต้องแปล Vision ใหม่");
                return;
            }
        }
        _lastVisionThumb = thumb;
        _lastVisionCallMs = Environment.TickCount64;

        SetStatus("Vision กำลังอ่านภาพ…");
        var (boxes, ms, err, providerName) = _service.TranslateVisionAsync(snap, _cts.Token).GetAwaiter().GetResult();
        _llmCalls = 1;
        _cacheHits = 0;
        _llmMs = ms;
        if (err is not null)
        {
            _log($"[vision] provider={providerName} err={err} ({ms} ms)");
            SetStatus("Vision ไม่สำเร็จ: " + err, isError: true);
            return;
        }

        var blocks = new List<TranslatedBlock>();
        foreach (var b in boxes)
        {
            var tr = (b.Translation ?? "").Trim();
            if (tr.Length == 0) continue;
            if (string.Equals(tr, (b.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var (rgb, _, std, _) = ColorSampler.Ring(snap, b.X, b.Y, b.W, b.H);
            blocks.Add(new TranslatedBlock(
                b.Text ?? "", tr, b.X, b.Y, b.W, b.H, Math.Max(8, b.H * 0.65),
                std <= ColorSampler.MaxRingStd ? rgb : null));
        }
        _log($"[vision] provider={providerName} boxes={boxes.Count} blocks={blocks.Count} ({ms} ms)");
        if (blocks.Count == 0)
        {
            SetStatus("Vision ไม่พบข้อความที่แปลได้");
            return;
        }

        _blocks = blocks;
        _lastScreenHash = "";
        _prevKeys.Clear();
        _pendingConfirm.Clear();
        Interlocked.Exchange(ref _confirmRequest, 0);
        RaiseBlocks();
        PushOverlay(snap.Width, snap.Height);
        SetStatus($"Vision แปลแล้ว {blocks.Count} จุด · {ms} ms");
    }

    // ------------------------------------------------------------------ helpers

    private bool VisionAvailable()
    {
        var p = _s.Providers.FirstOrDefault(x => x.IsDefaultVision && x.Enabled)
                ?? _s.Providers.FirstOrDefault(x => x.IsDefaultText && x.Enabled);
        return p is not null && !string.IsNullOrWhiteSpace(p.EffectiveVisionModel);
    }

    private string DescribeProvider()
    {
        var text = _s.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
        var vision = _s.Providers.FirstOrDefault(p => p.IsDefaultVision && p.Enabled);
        var parts = new List<string>();
        if (text is not null) parts.Add($"ข้อความ: {text.Name} · {text.Model}");
        if (vision is not null && !ReferenceEquals(vision, text)) parts.Add($"Vision: {vision.Name} · {vision.EffectiveVisionModel}");
        return string.Join(" | ", parts);
    }

    private void ClearBlocks()
    {
        _blocks = Array.Empty<TranslatedBlock>();
        RaiseBlocks();
        try
        {
            if (_ui.CheckAccess()) _overlay.Clear();
            else _ui.BeginInvoke(new Action(() => { try { _overlay.Clear(); } catch { /* ignore */ } }));
        }
        catch { /* ignore */ }
    }

    private void PushOverlay(int frameW, int frameH)
    {
        var blocks = _blocks;
        void Push()
        {
            try { _overlay.ShowBlocks(blocks, frameW, frameH, _s.Overlay); } catch { /* ignore */ }
        }
        if (_ui.CheckAccess()) Push();
        else _ui.BeginInvoke(new Action(Push));
    }

    private void SetStatus(string message, bool isError = false)
    {
        _message = message;
        _isError = isError;
        RaiseStatus();
    }

    private EngineStatus BuildStatus() => new(
        _running, _auto, _showOverlay, _exe, _title, _s.Engine.Mode, _message, _isError,
        _ocrMs, _llmMs, _cacheHits, _llmCalls, _blocks.Count, _providerInfo);

    private void RaiseStatus()
    {
        var st = BuildStatus();
        try
        {
            if (_ui.CheckAccess()) StatusChanged?.Invoke(st);
            else _ui.BeginInvoke(new Action(() => StatusChanged?.Invoke(st)));
        }
        catch { /* ignore */ }
    }

    private void RaiseBlocks()
    {
        var b = _blocks;
        try
        {
            if (_ui.CheckAccess()) BlocksChanged?.Invoke(b);
            else _ui.BeginInvoke(new Action(() => BlocksChanged?.Invoke(b)));
        }
        catch { /* ignore */ }
    }

    public void Dispose()
    {
        try { StopCore("ปิดการทำงาน"); } catch { /* ignore */ }
        try { _capture?.Dispose(); } catch { /* ignore */ }
        try { _worker?.Join(1500); } catch { /* ignore */ }
        try { _cts.Dispose(); } catch { /* ignore */ }
        try { _signal.Dispose(); } catch { /* ignore */ }
    }
}
