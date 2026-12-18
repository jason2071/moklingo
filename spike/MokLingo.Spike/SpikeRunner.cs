using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Windows.Media.Ocr;

namespace MokLingo.Spike;

internal sealed class SpikeOptions
{
    public string Target = "";
    public int Seconds = 10;
    public string? OutDir = "spike/out";
    public string? LogFile;
    public bool Dump;
    public bool Overlay;
    public bool TestBoxes = true;
    public bool Ocr;
    public bool Llm;
    public bool Vision;
    public bool ClickthroughCheck = true;
    public bool Foreground;
    public string Endpoint = "http://localhost:1235/v1";
    public string ApiKey = "";
    public string Model = "";
    public int SampleMs = 300;
    public double DiffRatio = 0.0015;
    public int DiffLevel = 20;
    public bool HideConsole;
    public bool DumpEvery;
    public int FocusThreshold = 30;
    public int StableSamples = 2;
    public int HiDelta = 45;
    public int HiFocus = 120;          // single-frame dense change at high delta (text/button/panel change)
    public int HiStableFocus = 45;     // persistent dense change at high delta
    public bool LogOnly;
    public int BatchSize = 10;
    public List<(int X, int Y)> Clicks = new();
    public int ClickDelayMs = 3500;
    public int ClickIntervalMs = 3000;
    public bool List;

    public static SpikeOptions Parse(string[] args)
    {
        var o = new SpikeOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (a)
            {
                case "--target" or "-t": o.Target = Next() ?? ""; break;
                case "--seconds": o.Seconds = int.Parse(Next() ?? "10"); break;
                case "--out": o.OutDir = Next(); break;
                case "--log": o.LogFile = Next(); break;
                case "--dump": o.Dump = true; break;
                case "--overlay": o.Overlay = true; break;
                case "--testboxes": o.TestBoxes = true; break;
                case "--no-testboxes": o.TestBoxes = false; break;
                case "--ocr": o.Ocr = true; break;
                case "--llm": o.Llm = true; break;
                case "--vision": o.Vision = true; break;
                case "--no-clickthrough": o.ClickthroughCheck = false; break;
                case "--foreground": o.Foreground = true; break;
                case "--endpoint": o.Endpoint = Next() ?? o.Endpoint; break;
                case "--apikey": o.ApiKey = Next() ?? ""; break;
                case "--model": o.Model = Next() ?? ""; break;
                case "--sample-ms": o.SampleMs = int.Parse(Next() ?? "300"); break;
                case "--diff-ratio": o.DiffRatio = double.Parse(Next() ?? "0.0015", CultureInfo.InvariantCulture); break;
                case "--diff-level": o.DiffLevel = int.Parse(Next() ?? "20"); break;
                case "--diff-focus": o.FocusThreshold = int.Parse(Next() ?? "30"); break;
                case "--stable-samples": o.StableSamples = int.Parse(Next() ?? "2"); break;
                case "--hi-delta": o.HiDelta = int.Parse(Next() ?? "45"); break;
                case "--hi-focus": o.HiFocus = int.Parse(Next() ?? "120"); break;
                case "--hi-stable": o.HiStableFocus = int.Parse(Next() ?? "45"); break;
                case "--log-only": o.LogOnly = true; break;
                case "--batch": o.BatchSize = int.Parse(Next() ?? "10"); break;
                case "--hide-console": o.HideConsole = true; break;
                case "--dump-every": o.DumpEvery = true; break;
                case "--click":
                {
                    var parts = (Next() ?? "").Split(',');
                    if (parts.Length == 2) o.Clicks.Add((int.Parse(parts[0]), int.Parse(parts[1])));
                    break;
                }
                case "--click-delay": o.ClickDelayMs = int.Parse(Next() ?? "3500"); break;
                case "--click-interval": o.ClickIntervalMs = int.Parse(Next() ?? "3000"); break;
                case "--list": o.List = true; break;
                default: throw new ArgumentException("unknown arg: " + a);
            }
        }
        if (o.Ocr || o.Llm || o.Vision) o.Overlay = true;
        return o;
    }
}

internal sealed class SpikeRunner : IDisposable
{
    private const int DebounceMs = 350;
    private const int MaxDebounceWaitMs = 1500;

    private const string VisionPrompt =
        "You are a game screen translator. Look at this screenshot of a game. Find every readable piece of game text " +
        "(dialogue, menu items, buttons, HUD labels; ignore tiny decorative text and watermark-like text). For each one, " +
        "transcribe the original text and translate it to Thai. Reply with ONLY valid JSON (no markdown, no commentary) " +
        "in this shape: {\"boxes\":[{\"text\":\"<original>\",\"translation\":\"<Thai>\",\"box\":[x1,y1,x2,y2],\"confidence\":0.0}]} " +
        "where box coordinates are normalized 0-1000 relative to the image (x1,y1 = top-left, x2,y2 = bottom-right).";

    private readonly SpikeOptions _o;
    private readonly long _t0 = Environment.TickCount64;
    private IntPtr _targetHwnd;

    private WgcCapture? _capture;
    private OverlayWindow? _overlay;
    private OcrEngine? _ocrEngine;
    private LlmClient? _llm;

    private Thread? _worker;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly object _gate = new();
    private FrameSnapshot? _pending;
    private bool _signaled;
    private volatile bool _stop;

    // sampling (WGC thread only)
    private byte[]? _prevThumb;
    private byte[]? _refThumb;
    private readonly int[] _stableCounts = new int[FrameDiff.ThumbCount];
    private readonly int[] _stableCountsHi = new int[FrameDiff.ThumbCount];
    private long _lastSampleMs;
    private int _samples;
    private long _framesSeen;
    private long _lastFrameMs;
    private double _maxFrameGapMs;

    // worker
    private long _framesDelivered;
    private string _lastTextHash = "";
    private int _ocrRuns, _llmCalls, _visionCalls;
    private readonly List<long> _ocrMsList = new();
    private readonly List<long> _llmMsList = new();
    private string? _firstDumpPath;

    // overlay
    private bool _clickthroughChecked;
    private long _nextAlignLogMs;
    private bool _captureClosed;
    private string _closeReason = "";
    private long _nextClickMs;
    private int _clickIndex;
    private readonly List<OverlayBox> _testBoxes = new();
    private IReadOnlyList<OverlayBox> _ocrBoxes = Array.Empty<OverlayBox>();
    private IReadOnlyList<OverlayBox> _currentBoxes = Array.Empty<OverlayBox>();
    private int _testFrameW, _testFrameH;

    public SpikeRunner(SpikeOptions options)
    {
        _o = options;
    }

    public async Task<int> RunAsync()
    {
        var target = WindowFinder.Find(_o.Target);
        if (target is null)
        {
            Log.Line($"[find] target '{_o.Target}' not found. visible top-level windows:");
            foreach (var w in WindowFinder.ListVisible().OrderByDescending(w => w.Area).Take(25))
                Log.Line("   " + w);
            return 2;
        }
        _targetHwnd = target.Hwnd;
        Log.Line("[find] target: " + target);

        try
        {
            _capture = new WgcCapture(target.Hwnd);
        }
        catch (Exception ex)
        {
            Log.Line("[wgc] failed to start capture: " + ex);
            return 3;
        }
        Log.Line("[wgc] " + _capture.InitInfo);
        _capture.FrameArrived += OnFrameData;
        _capture.CaptureClosed += OnCaptureClosed;

        if (_o.HideConsole)
        {
            var con = Native.GetConsoleWindow();
            if (con != IntPtr.Zero) Native.ShowWindow(con, 0);
        }

        if (_o.Llm || _o.Vision)
        {
            _llm = new LlmClient { Endpoint = _o.Endpoint, ApiKey = _o.ApiKey, Model = _o.Model };
            try
            {
                var model = await _llm.ResolveModelAsync();
                Log.Line($"[llm] endpoint={_o.Endpoint} model={model}");
            }
            catch (Exception ex)
            {
                Log.Line("[llm] cannot resolve model: " + ex.Message);
                return 4;
            }
        }

        if (_o.Ocr)
        {
            Log.Line($"[ocr] available recognizer languages: {WindowsOcr.DescribeLanguages()}");
            _ocrEngine = WindowsOcr.TryCreate("en-US");
            if (_ocrEngine is null)
            {
                Log.Line("[ocr] en-US OCR engine unavailable");
                if (!_o.Vision) return 5;
            }
            else
            {
                Log.Line($"[ocr] engine=en-US maxImageDimension={OcrEngine.MaxImageDimension}");
            }
        }

        if (_o.Overlay)
        {
            _overlay = new OverlayWindow(target.Hwnd);
            _overlay.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            _overlay.Follow(true);
            RebuildTestBoxes();
            PushOverlay();
            Native.GetWindowRect(_overlay.Hwnd, out var orect);
            var ex = Native.GetWindowLongPtr(_overlay.Hwnd, Native.GWL_EXSTYLE).ToInt64();
            Log.Line($"[overlay] shown hwnd=0x{_overlay.Hwnd.ToInt64():X} exStyle=0x{ex:X} rect={orect} frame={_capture.Width}x{_capture.Height}");
        }

        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "spike-worker" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();

        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Tick(), System.Windows.Threading.Dispatcher.CurrentDispatcher);
        timer.Start();

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < _o.Seconds && !_captureClosed && !_stop)
            await Task.Delay(100);

        timer.Stop();
        _stop = true;
        _cts.Cancel();
        try { _signal.Release(); } catch { /* already released */ }
        _worker.Join(4000);

        LogSummary();
        return _captureClosed ? 6 : 0;
    }

    // ------------------------------------------------------------------ WGC thread

    private void OnCaptureClosed(string reason)
    {
        _captureClosed = true;
        _closeReason = reason;
        Log.Line("[wgc] closed: " + reason);
    }

    private void OnFrameData(FrameData fd)
    {
        long now = fd.TimestampMs;
        long seen = Interlocked.Increment(ref _framesSeen);
        if (seen > 1)
        {
            long gap = now - _lastFrameMs;
            if (gap > _maxFrameGapMs) _maxFrameGapMs = gap;
        }
        _lastFrameMs = now;

        if (now - _lastSampleMs < _o.SampleMs) return;
        _lastSampleMs = now;

        var thumb = FrameDiff.Thumb(fd.Bgra, fd.Width, fd.Height);
        _samples++;

        if (_refThumb is null)
        {
            _refThumb = thumb;
            _prevThumb = thumb;
            Log.Line($"[sample {_samples,3}] t={now - _t0,6}ms {fd.Width}x{fd.Height} (first frame) -> TRIGGER");
            Trigger(fd, now);
            return;
        }

        var dLo = FrameDiff.Compare(_prevThumb!, thumb, _o.DiffLevel);
        var dHi = FrameDiff.Compare(_prevThumb!, thumb, _o.HiDelta);
        _prevThumb = thumb;

        var (stableCells, stableFocus) = FrameDiff.UpdateStable(_refThumb, thumb, _stableCounts, _o.StableSamples, _o.DiffLevel);
        var (stableHiCells, stableHiFocus) = FrameDiff.UpdateStable(_refThumb, thumb, _stableCountsHi, 2, _o.HiDelta);

        // Trigger = dense change at high delta (text / button / panel changed), either immediately or persistent.
        // Animated backgrounds (water shimmer) produce scattered low-delta changes that move around.
        bool trigger = !_o.LogOnly && (dHi.FocusMax >= _o.HiFocus || stableHiFocus >= _o.HiStableFocus);
        Log.Line($"[sample {_samples,3}] t={now - _t0,6}ms meanAbs={dLo.MeanAbs,5:F2} chg={dLo.ChangedPixels,4} f1lo={dLo.FocusMax,3} f1hi={dHi.FocusMax,3} sLo={stableFocus,3} sHi={stableHiFocus,3} (sCells={stableCells,3}/{stableHiCells,3}) -> {(trigger ? "TRIGGER" : "idle")}");

        if (!trigger) return;

        _refThumb = thumb;
        Array.Clear(_stableCounts);
        Array.Clear(_stableCountsHi);
        Trigger(fd, now);
    }

    private void Trigger(FrameData fd, long now)
    {
        var snap = new FrameSnapshot
        {
            Width = fd.Width,
            Height = fd.Height,
            Bgra = fd.Bgra.AsSpan(0, fd.Width * fd.Height * 4).ToArray(),
            TimestampMs = now,
            FrameIndex = fd.Index,
        };
        Post(snap);
    }

    private void Post(FrameSnapshot s)
    {
        bool release = false;
        lock (_gate)
        {
            _pending = s;
            if (!_signaled)
            {
                _signaled = true;
                release = true;
            }
        }
        if (release) _signal.Release();
    }

    private FrameSnapshot? TakePending()
    {
        lock (_gate)
        {
            _signaled = false;
            var s = _pending;
            _pending = null;
            return s;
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
            var sw = Stopwatch.StartNew();
            while (true)
            {
                var s = TakePending();
                if (s is not null) snap = s;
                Thread.Sleep(DebounceMs);
                if (!HasPending || sw.ElapsedMilliseconds > MaxDebounceWaitMs) break;
            }
            if (snap is null) continue;

            Interlocked.Increment(ref _framesDelivered);
            try
            {
                ProcessSnapshot(snap);
            }
            catch (Exception ex)
            {
                Log.Line("[worker] error: " + ex);
            }
        }
    }

    private void ProcessSnapshot(FrameSnapshot snap)
    {
        long t = snap.TimestampMs - _t0;
        Log.Line($"[worker] process frame #{snap.FrameIndex} {snap.Width}x{snap.Height} t={t}ms");

        if (_o.Dump && (_firstDumpPath is null || _o.DumpEvery) && _o.OutDir is not null)
        {
            var path = OutPath($"frame_{snap.TimestampMs - _t0:D5}ms.png");
            ImageIo.SavePng(ImageIo.ToBitmap(snap), path);
            _firstDumpPath ??= path;
            Log.Line("[dump] " + path);
        }

        if (!_o.Ocr && !_o.Vision)
            return;

        var nonEmpty = new List<OcrTextLine>();

        if (_o.Ocr && _ocrEngine is not null)
        {
            var sw = Stopwatch.StartNew();
            var lines = WindowsOcr.Recognize(_ocrEngine, snap);
            sw.Stop();
            _ocrMsList.Add(sw.ElapsedMilliseconds);
            _ocrRuns++;
            Log.Line($"[ocr] {lines.Count} lines in {sw.ElapsedMilliseconds}ms");
            foreach (var l in lines)
                Log.Line($"   [ocr-rect] ({l.X:F0},{l.Y:F0}) {l.W:F0}x{l.H:F0} \"{l.Text}\"");

            nonEmpty = lines.Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToList();
            string norm = TextHash.Normalize(string.Join("\n", nonEmpty.Select(l => l.Text)));
            string hash = TextHash.Sha(norm);
            _ocrBoxes = nonEmpty.Select(l => new OverlayBox { Kind = "ocr", X = l.X - 2, Y = l.Y - 2, W = l.W + 4, H = l.H + 4 }).ToList();

            if (hash == _lastTextHash)
            {
                Log.Line($"[ocr] text unchanged (hash={hash}) -> skip LLM");
                _currentBoxes = Array.Empty<OverlayBox>();
                PushOverlay();
            }
            else
            {
                _lastTextHash = hash;

                if (_o.Llm && _llm is not null && nonEmpty.Count > 0)
                {
                    var items = nonEmpty.Select((l, i) => new LlmItem(i, l.Text)).ToList();
                    var tr = TranslateBatched(items, _o.BatchSize);
                    var trBoxes = new List<OverlayBox>();
                    foreach (var (l, i) in nonEmpty.Select((l, i) => (l, i)))
                    {
                        string thai = tr.TryGetValue(i, out var v) && !string.IsNullOrWhiteSpace(v) ? v : "";
                        Log.Line($"   [pair {i}] EN: {l.Text}");
                        Log.Line($"             TH: {thai}");
                        if (thai.Length == 0) continue;
                        var (ringRgb, _, ringStd, _) = ColorSampler.Ring(snap, l.X, l.Y, l.W, l.H);
                        trBoxes.Add(new OverlayBox
                        {
                            Kind = "tr",
                            X = l.X - 3, Y = l.Y - 3, W = l.W + 6, H = l.H + 6,   // card covers the original glyphs (+3 px bleed)
                            GlyphH = l.H,                                          // font size matches the original glyph-box height
                            BgRgb = ringStd <= ColorSampler.MaxRingStd ? ringRgb : null,
                            Text = thai,
                        });
                    }
                    _currentBoxes = trBoxes;
                    PushOverlay();

                    if (_o.Dump && _o.OutDir is not null)
                    {
                        var p = OutPath($"annotated_text_{DateTime.Now:HHmmss}.png");
                        ImageIo.SaveAnnotated(ImageIo.ToBitmap(snap), _ocrBoxes.Concat(trBoxes).ToList(), p);
                        Log.Line("[dump] " + p);
                    }
                }
                else
                {
                    _currentBoxes = Array.Empty<OverlayBox>();
                    PushOverlay();
                }
            }
        }

        if (_o.Vision && _llm is not null)
        {
            var sw = Stopwatch.StartNew();
            byte[] jpeg = ImageIo.EncodeJpeg(ImageIo.ToBitmap(snap), 85, 1600);
            Log.Line($"[vision] jpeg={jpeg.Length / 1024}KB");
            LlmCallResult res;
            try { res = _llm.VisionAsync(jpeg, VisionPrompt).GetAwaiter().GetResult(); }
            catch (Exception ex) { res = new LlmCallResult { Ok = false, Error = ex.Message }; }
            sw.Stop();
            _visionCalls++;
            Log.Line($"[vision] ok={res.Ok} latency={res.LatencyMs}ms (wall={sw.ElapsedMilliseconds}ms) error={res.Error ?? "-"} usage={res.Usage}");
            if (!string.IsNullOrEmpty(res.Content)) Log.Line("[vision] content: " + OneLine(res.Content));
            if (!res.Ok)
            {
                Log.Line("[vision] raw: " + OneLine(LlmClient.Trunc(res.Raw, 600)));
                return;
            }

            List<VisionBox> vboxes;
            try { vboxes = LlmClient.ParseVisionBoxes(res.Content, snap.Width, snap.Height); }
            catch (Exception ex) { Log.Line("[vision] parse failed: " + ex.Message); return; }

            Log.Line($"[vision] parsed {vboxes.Count} boxes");
            var vAll = new List<OverlayBox>();
            var vTr = new List<OverlayBox>();
            foreach (var b in vboxes)
            {
                Log.Line($"   [vbox] conf={b.Confidence:F2} ({b.X:F0},{b.Y:F0}) {b.W:F0}x{b.H:F0} EN: {OneLine(b.Text)} | TH: {OneLine(b.Translation)}");
                vAll.Add(new OverlayBox { Kind = "ocr", X = b.X, Y = b.Y, W = b.W, H = b.H });
                if (string.IsNullOrWhiteSpace(b.Translation)) continue;
                var (vRgb, _, vStd, _) = ColorSampler.Ring(snap, b.X, b.Y, b.W, b.H);
                var tb = new OverlayBox
                {
                    Kind = "tr",
                    X = b.X - 3, Y = b.Y - 3, W = b.W + 6, H = b.H + 6,
                    GlyphH = b.H,
                    BgRgb = vStd <= ColorSampler.MaxRingStd ? vRgb : null,
                    Text = b.Translation,
                };
                vTr.Add(tb);
                vAll.Add(tb);
            }
            _currentBoxes = vTr;
            PushOverlay();

            if (_o.Dump && _o.OutDir is not null)
            {
                var p = OutPath($"annotated_vision_{DateTime.Now:HHmmss}.png");
                ImageIo.SaveAnnotated(ImageIo.ToBitmap(snap), vAll, p);
                Log.Line("[dump] " + p);
            }
        }
    }

    /// <summary>Splits the lines into small batches (local models drop items when a single request is too long),
    /// then retries whatever is still missing once as half-size batches.</summary>
    private Dictionary<int, string> TranslateBatched(IReadOnlyList<LlmItem> items, int batchSize)
    {
        var results = new Dictionary<int, string>();
        var sw = Stopwatch.StartNew();
        long latencySum = 0;
        int calls = 0, okCalls = 0;
        var pending = items.ToList();

        for (int round = 0; round < 2 && pending.Count > 0; round++)
        {
            var stillMissing = new List<LlmItem>();
            int size = round == 0 ? batchSize : Math.Max(1, batchSize / 2);
            foreach (var chunk in Chunk(pending, size))
            {
                LlmCallResult res;
                try { res = _llm!.TranslateAsync(chunk).GetAwaiter().GetResult(); }
                catch (Exception ex) { res = new LlmCallResult { Ok = false, Error = ex.Message }; }
                calls++;
                _llmCalls++;
                _llmMsList.Add(res.LatencyMs);
                latencySum += res.LatencyMs;
                if (res.Ok) okCalls++;
                Log.Line($"[llm] round={round + 1} batch={chunk[0].Id}..{chunk[^1].Id} ({chunk.Count}) ok={res.Ok} latency={res.LatencyMs}ms error={res.Error ?? "-"} usage={OneLine(res.Usage)}");
                foreach (var it in res.Items) results[it.Id] = it.Translation;
                foreach (var it in chunk)
                    if (!results.TryGetValue(it.Id, out var t) || string.IsNullOrWhiteSpace(t)) stillMissing.Add(it);
            }
            pending = stillMissing;
        }

        sw.Stop();
        Log.Line($"[llm] done items={items.Count} translated={results.Values.Count(v => !string.IsNullOrWhiteSpace(v))} missing={pending.Count} calls={calls} okCalls={okCalls} latencySum={latencySum}ms wall={sw.ElapsedMilliseconds}ms");
        return results;
    }

    private static IEnumerable<List<T>> Chunk<T>(List<T> source, int size)
    {
        for (int i = 0; i < source.Count; i += size)
            yield return source.GetRange(i, Math.Min(size, source.Count - i));
    }

    // ------------------------------------------------------------------ UI thread

    private void Tick()
    {
        if (_overlay is null || _capture is null) return;
        if (!Native.IsWindow(_targetHwnd))
        {
            _captureClosed = true;
            _closeReason = "target window destroyed";
            return;
        }

        _overlay.Follow(true);
        long now = Environment.TickCount64 - _t0;

        if (_o.TestBoxes && _capture.Width > 0 && (_capture.Width != _testFrameW || _capture.Height != _testFrameH))
        {
            RebuildTestBoxes();
            PushOverlay();
        }

        if (_o.Foreground && _capture.FrameCount > 0 && now > 250 && Native.GetForegroundWindow() != _targetHwnd && now < 4000)
        {
            // Background processes are denied SetForegroundWindow; a synthetic ALT tap unlocks the foreground lock.
            Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
            Native.ShowWindow(_targetHwnd, 9 /* SW_RESTORE */);
            Native.BringWindowToTop(_targetHwnd);
            Native.SetForegroundWindow(_targetHwnd);
            Log.Line("[foreground] requested, fg now=0x" + Native.GetForegroundWindow().ToInt64().ToString("X"));
        }

        if (_o.Clicks.Count > 0 && Native.GetForegroundWindow() == _targetHwnd)
        {
            if (_nextClickMs == 0) _nextClickMs = now + _o.ClickDelayMs;
            if (_clickIndex < _o.Clicks.Count && now >= _nextClickMs)
            {
                var (cx, cy) = _o.Clicks[_clickIndex++];
                var r = Native.GetExtendedFrameBounds(_targetHwnd);
                int sx = r.Left + cx, sy = r.Top + cy;
                Native.SetCursorPos(sx, sy);
                Thread.Sleep(40);
                Native.mouse_event(0x0002 /* LEFTDOWN */, 0, 0, 0, UIntPtr.Zero);
                Thread.Sleep(40);
                Native.mouse_event(0x0004 /* LEFTUP */, 0, 0, 0, UIntPtr.Zero);
                _nextClickMs = now + _o.ClickIntervalMs;
                Log.Line($"[click {_clickIndex}/{_o.Clicks.Count}] frame=({cx},{cy}) screen=({sx},{sy})");
            }
        }

        if (_o.ClickthroughCheck && !_clickthroughChecked && _capture.FrameCount > 0 && now > 800)
        {
            bool fgIsTarget = Native.GetForegroundWindow() == _targetHwnd;
            if (fgIsTarget || !_o.Foreground || now > 3000)
            {
                _clickthroughChecked = true;
                if (fgIsTarget) RunClickthroughCheck();
                else Log.Line("[clickthrough] SKIPPED: target is not foreground (another window covers it, check would be invalid)");
            }
        }

        if (now >= _nextAlignLogMs)
        {
            _nextAlignLogMs = now + 1000;
            var tr = Native.GetExtendedFrameBounds(_targetHwnd);
            Native.GetWindowRect(_overlay.Hwnd, out var or);
            Log.Line($"[align] t={now,5}ms target={tr} overlay={or} frame={_capture.Width}x{_capture.Height} frames={_capture.FrameCount} recreates={_capture.RecreateCount} fgIsTarget={Native.GetForegroundWindow() == _targetHwnd}");
        }
    }

    private void RunClickthroughCheck()
    {
        var r = Native.GetExtendedFrameBounds(_targetHwnd);
        var pts = new[]
        {
            new Native.POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height / 2 },
            new Native.POINT { X = r.Left + r.Width / 4, Y = r.Top + r.Height / 4 },
            new Native.POINT { X = r.Left + r.Width * 3 / 4, Y = r.Top + r.Height * 3 / 4 },
            new Native.POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height * 3 / 4 },
            new Native.POINT { X = r.Left + r.Width / 2, Y = r.Top + r.Height / 10 },
        };

        int pass = 0;
        var sb = new StringBuilder();
        foreach (var p in pts)
        {
            var hit = Native.WindowFromPoint(p);
            var root = Native.GetAncestor(hit, Native.GA_ROOT);
            bool ok = root == _targetHwnd;
            if (ok) pass++;
            sb.Append($" {p}->0x{root.ToInt64():X}{(ok ? "=target" : "!=target")};");
        }

        var ex = Native.GetWindowLongPtr(_overlay!.Hwnd, Native.GWL_EXSTYLE).ToInt64();
        Log.Line($"[clickthrough] WindowFromPoint hits target at {pass}/{pts.Length} points; overlay=0x{_overlay.Hwnd.ToInt64():X} exStyle=0x{ex:X} " +
                 $"(TRANSPARENT={(ex & Native.WS_EX_TRANSPARENT) != 0} NOACTIVATE={(ex & Native.WS_EX_NOACTIVATE) != 0} TOOLWINDOW={(ex & Native.WS_EX_TOOLWINDOW) != 0} LAYERED={(ex & Native.WS_EX_LAYERED) != 0}); " +
                 $"fg=0x{Native.GetForegroundWindow().ToInt64():X};{sb}");
    }

    // ------------------------------------------------------------------ overlay boxes

    private void RebuildTestBoxes()
    {
        if (_capture is null) return;
        _testFrameW = _capture.Width;
        _testFrameH = _capture.Height;
        _testBoxes.Clear();
        _testBoxes.Add(new OverlayBox { Kind = "border", X = 0, Y = 0, W = _testFrameW, H = _testFrameH });
        double testH = Math.Max(36, _testFrameH * 0.07);
        _testBoxes.Add(new OverlayBox
        {
            Kind = "tr",
            X = _testFrameW * 0.30,
            Y = _testFrameH * 0.06,
            W = _testFrameW * 0.40,
            H = testH,
            GlyphH = testH * 0.42,
            Text = "ทดสอบ MokLingo overlay ไทย 123",
        });
    }

    private void PushOverlay()
    {
        if (_overlay is null || _capture is null) return;
        if (_capture.Width <= 0 || _capture.Height <= 0) return;

        var all = new List<OverlayBox>();
        if (_o.TestBoxes) all.AddRange(_testBoxes);
        // OCR outlines are debug-only: show them only when there are no translation cards to display.
        if (_currentBoxes.Count == 0) all.AddRange(_ocrBoxes);
        else all.AddRange(_currentBoxes);
        _overlay.ShowBoxes(all, _capture.Width, _capture.Height);
    }

    // ------------------------------------------------------------------ misc

    private string OutPath(string name)
    {
        var dir = _o.OutDir ?? "spike/out";
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    private static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " ");

    private void LogSummary()
    {
        var proc = Process.GetCurrentProcess();
        double avgOcr = _ocrMsList.Count > 0 ? _ocrMsList.Average() : 0;
        double avgLlm = _llmMsList.Count > 0 ? _llmMsList.Average() : 0;
        Log.Line("================ SUMMARY ================");
        Log.Line($"framesSeen={_framesSeen} samples={_samples} workerSnapshots={_framesDelivered} recreates={_capture?.RecreateCount ?? 0} maxFrameGap={_maxFrameGapMs:F0}ms closed={_captureClosed} reason='{_closeReason}'");
        Log.Line($"ocrRuns={_ocrRuns} avgOcr={avgOcr:F0}ms llmCalls={_llmCalls} avgLlm={avgLlm:F0}ms visionCalls={_visionCalls}");
        Log.Line($"workingSet={proc.WorkingSet64 / (1024 * 1024)}MB peakWorkingSet={proc.PeakWorkingSet64 / (1024 * 1024)}MB totalCpu={proc.TotalProcessorTime.TotalMilliseconds:F0}ms uptime={(Environment.TickCount64 - _t0)}ms");
        Log.Line($"firstDump={_firstDumpPath ?? "-"} outDir={(string.IsNullOrEmpty(_o.OutDir) ? "-" : Path.GetFullPath(_o.OutDir))}");
    }

    public void Dispose()
    {
        _stop = true;
        _cts.Cancel();
        try { _signal.Release(); } catch { }
        try { _worker?.Join(1000); } catch { }
        try { _capture?.Dispose(); } catch { }
        try { _overlay?.Close(); } catch { }
        _cts.Dispose();
        _signal.Dispose();
    }
}
