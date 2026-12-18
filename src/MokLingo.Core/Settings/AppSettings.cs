using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace MokLingo.Core.Settings;

public sealed class GeneralSettings : ObservableObject
{
    private string _sourceLanguage = "en";
    private string _targetLanguage = "th";
    private bool _startWithWindows;
    private bool _startMinimizedToTray = true;
    private bool _hideOverlayWhenNotForeground = true;
    private string _lastTargetExe = "";

    /// <summary>Exe name of the last game window that was translated (pre-selected in the Inspector).</summary>
    public string LastTargetExe { get => _lastTargetExe; set => SetField(ref _lastTargetExe, value ?? ""); }

    /// <summary>Source language code: "en" (default), "auto", "ja", "zh-Hans", "zh-Hant", "ko".</summary>
    public string SourceLanguage { get => _sourceLanguage; set => SetField(ref _sourceLanguage, value); }

    /// <summary>Target language code: "th" (default).</summary>
    public string TargetLanguage { get => _targetLanguage; set => SetField(ref _targetLanguage, value); }

    public bool StartWithWindows { get => _startWithWindows; set => SetField(ref _startWithWindows, value); }
    public bool StartMinimizedToTray { get => _startMinimizedToTray; set => SetField(ref _startMinimizedToTray, value); }
    public bool HideOverlayWhenNotForeground { get => _hideOverlayWhenNotForeground; set => SetField(ref _hideOverlayWhenNotForeground, value); }
}

public sealed class EngineSettings : ObservableObject
{
    public const string ModeHybrid = "hybrid";
    public const string ModeOcrLlm = "ocr+llm";
    public const string ModeVision = "vision";

    private string _mode = ModeHybrid;
    private bool _autoVisionFallback = true;
    private int _textBatchSize = 10;
    private int _maxTokens = 1024;
    private double _temperature = 0.2;
    private int _requestTimeoutSec = 60;
    private string _customPrompt = "";

    // Change detection (calibrated in the P0 spike; see spike/RESULTS.md)
    private int _sampleIntervalMs = 300;
    private int _debounceMs = 350;
    private int _hiFocusThreshold = 100;
    private int _hiStableFocusThreshold = 100;
    private double _activityMeanAbs = 0.3;
    private double _ocrPollMaxPerSec = 2.5;
    private double _ocrBackoffSec = 1.5;
    private int _stableSamples = 2;

    public string Mode { get => _mode; set => SetField(ref _mode, value); }
    public bool AutoVisionFallback { get => _autoVisionFallback; set => SetField(ref _autoVisionFallback, value); }
    public int TextBatchSize { get => _textBatchSize; set => SetField(ref _textBatchSize, value); }
    public int MaxTokens { get => _maxTokens; set => SetField(ref _maxTokens, value); }
    public double Temperature { get => _temperature; set => SetField(ref _temperature, value); }
    public int RequestTimeoutSec { get => _requestTimeoutSec; set => SetField(ref _requestTimeoutSec, value); }
    public string CustomPrompt { get => _customPrompt; set => SetField(ref _customPrompt, value); }

    public int SampleIntervalMs { get => _sampleIntervalMs; set => SetField(ref _sampleIntervalMs, value); }
    public int DebounceMs { get => _debounceMs; set => SetField(ref _debounceMs, value); }
    public int HiFocusThreshold { get => _hiFocusThreshold; set => SetField(ref _hiFocusThreshold, value); }
    public int HiStableFocusThreshold { get => _hiStableFocusThreshold; set => SetField(ref _hiStableFocusThreshold, value); }
    public double ActivityMeanAbs { get => _activityMeanAbs; set => SetField(ref _activityMeanAbs, value); }
    public double OcrPollMaxPerSec { get => _ocrPollMaxPerSec; set => SetField(ref _ocrPollMaxPerSec, value); }
    public double OcrBackoffSec { get => _ocrBackoffSec; set => SetField(ref _ocrBackoffSec, value); }
    public int StableSamples { get => _stableSamples; set => SetField(ref _stableSamples, value); }
}

public sealed class OverlaySettings : ObservableObject
{
    private string _fontFamily = "Leelawadee UI";
    private double _fontScalePercent = 100;
    private double _shrinkFloorPercent = 72;
    private double _minFontDip = 9;
    private double _maxFontDip = 0;
    private double _padX = 3;
    private double _padY = 1;
    private double _cornerRadius = 3;
    private double _cardOpacityPercent = 100;
    private bool _sampleBackground = true;
    private string _fallbackCardColor = "#101010";
    private bool _autoTextColor = true;
    private string _textColor = "#FFFFFF";

    /// <summary>Font family name (or comma separated fallback list) installed in Windows.</summary>
    public string FontFamily { get => _fontFamily; set => SetField(ref _fontFamily, value); }

    /// <summary>Font size relative to the original text size in the game (100 = same size).</summary>
    public double FontScalePercent { get => _fontScalePercent; set => SetField(ref _fontScalePercent, value); }

    /// <summary>When a translation is too wide it shrinks down to this percentage before wrapping/growing.</summary>
    public double ShrinkFloorPercent { get => _shrinkFloorPercent; set => SetField(ref _shrinkFloorPercent, value); }

    public double MinFontDip { get => _minFontDip; set => SetField(ref _minFontDip, value); }

    /// <summary>0 = no upper limit.</summary>
    public double MaxFontDip { get => _maxFontDip; set => SetField(ref _maxFontDip, value); }

    public double PadX { get => _padX; set => SetField(ref _padX, value); }
    public double PadY { get => _padY; set => SetField(ref _padY, value); }
    public double CornerRadius { get => _cornerRadius; set => SetField(ref _cornerRadius, value); }
    public double CardOpacityPercent { get => _cardOpacityPercent; set => SetField(ref _cardOpacityPercent, value); }

    /// <summary>Sample the background color around the original text from the captured frame (looks seamless on buttons/panels).</summary>
    public bool SampleBackground { get => _sampleBackground; set => SetField(ref _sampleBackground, value); }

    /// <summary>Card color when background sampling is off or the background is busy (hex #RRGGBB).</summary>
    public string FallbackCardColor { get => _fallbackCardColor; set => SetField(ref _fallbackCardColor, value); }

    /// <summary>Pick black/white text automatically from the card brightness.</summary>
    public bool AutoTextColor { get => _autoTextColor; set => SetField(ref _autoTextColor, value); }

    /// <summary>Text color when automatic contrast is off (hex #RRGGBB).</summary>
    public string TextColor { get => _textColor; set => SetField(ref _textColor, value); }
}

public sealed class HotkeySettings : ObservableObject
{
    private string _toggleAuto = "Ctrl+Alt+T";
    private string _translateNow = "Ctrl+Alt+R";
    private string _visionOnce = "Ctrl+Alt+V";
    private string _toggleInspector = "Ctrl+Alt+I";
    private string _toggleOverlay = "Ctrl+Alt+H";

    public string ToggleAuto { get => _toggleAuto; set => SetField(ref _toggleAuto, value); }
    public string TranslateNow { get => _translateNow; set => SetField(ref _translateNow, value); }
    public string VisionOnce { get => _visionOnce; set => SetField(ref _visionOnce, value); }
    public string ToggleInspector { get => _toggleInspector; set => SetField(ref _toggleInspector, value); }
    public string ToggleOverlay { get => _toggleOverlay; set => SetField(ref _toggleOverlay, value); }
}

public sealed class ProviderConfig : ObservableObject
{
    private string _id = "";
    private string _name = "";
    private string _baseUrl = "";
    private string _model = "";
    private string _visionModel = "";
    private bool _isDefaultText;
    private bool _isDefaultVision;
    private bool _enabled = true;

    /// <summary>Stable id ("lmstudio", "openrouter", "ollama", "custom-xxxxxx"); also used to key the stored API key.</summary>
    public string Id { get => _id; set { if (SetField(ref _id, value)) { Raise(nameof(IsPreset)); Raise(nameof(SecretKey)); } } }

    public string Name { get => _name; set => SetField(ref _name, value); }

    /// <summary>OpenAI-compatible base URL, e.g. http://localhost:1235/v1 (the app appends /chat/completions and /models).</summary>
    public string BaseUrl { get => _baseUrl; set => SetField(ref _baseUrl, value); }

    public string Model { get => _model; set => SetField(ref _model, value); }

    /// <summary>Optional vision model; empty = same as Model.</summary>
    public string VisionModel { get => _visionModel; set => SetField(ref _visionModel, value); }

    public bool IsDefaultText { get => _isDefaultText; set => SetField(ref _isDefaultText, value); }
    public bool IsDefaultVision { get => _isDefaultVision; set => SetField(ref _isDefaultVision, value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }

    [JsonIgnore] public bool IsPreset => Id is "lmstudio" or "openrouter" or "ollama";
    [JsonIgnore] public string SecretKey => $"provider.{Id}.apiKey";
    [JsonIgnore] public string EffectiveVisionModel => string.IsNullOrWhiteSpace(VisionModel) ? Model : VisionModel;

    /// <summary>Used by UI Automation / screen readers as the list item name.</summary>
    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Id : Name;
}

public sealed class GlossaryEntry : ObservableObject
{
    private string _gameKey = "*";
    private string _source = "";
    private string _target = "";
    private string _note = "";
    private bool _enabled = true;

    /// <summary>"*" = all games, otherwise the game exe name, e.g. "LustIslandVillage.exe".</summary>
    public string GameKey { get => _gameKey; set => SetField(ref _gameKey, value); }

    public string Source { get => _source; set => SetField(ref _source, value); }
    public string Target { get => _target; set => SetField(ref _target, value); }
    public string Note { get => _note; set => SetField(ref _note, value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }
}

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public const string AllGamesKey = "*";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new();
    public EngineSettings Engine { get; set; } = new();
    public OverlaySettings Overlay { get; set; } = new();
    public HotkeySettings Hotkeys { get; set; } = new();
    public ObservableCollection<ProviderConfig> Providers { get; set; } = new();
    public ObservableCollection<GlossaryEntry> Glossary { get; set; } = new();

    public static AppSettings CreateDefault() => new()
    {
        Providers = new ObservableCollection<ProviderConfig>(CreatePresetProviders()),
    };

    public static IEnumerable<ProviderConfig> CreatePresetProviders() => new[]
    {
        new ProviderConfig
        {
            Id = "lmstudio",
            Name = "LM Studio (เครื่องนี้)",
            BaseUrl = "http://localhost:1235/v1",
            IsDefaultText = true,
            IsDefaultVision = true,
        },
        new ProviderConfig
        {
            Id = "openrouter",
            Name = "OpenRouter",
            BaseUrl = "https://openrouter.ai/api/v1",
        },
        new ProviderConfig
        {
            Id = "ollama",
            Name = "Ollama (เครื่องนี้)",
            BaseUrl = "http://localhost:11434/v1",
        },
    };

    /// <summary>Fills in missing sections, clamps numbers, and restores the preset providers if the list is empty.</summary>
    public void Normalize()
    {
        General ??= new();
        Engine ??= new();
        Overlay ??= new();
        Hotkeys ??= new();
        Providers ??= new ObservableCollection<ProviderConfig>();
        Glossary ??= new ObservableCollection<GlossaryEntry>();

        if (Providers.Count == 0)
            foreach (var p in CreatePresetProviders()) Providers.Add(p);

        foreach (var p in Providers)
        {
            p.BaseUrl = (p.BaseUrl ?? "").Trim();
            p.Name ??= "";
            p.Model ??= "";
            p.VisionModel ??= "";
            if (string.IsNullOrWhiteSpace(p.Id)) p.Id = "custom-" + Guid.NewGuid().ToString("N")[..6];
        }

        foreach (var g in Glossary)
        {
            g.GameKey = string.IsNullOrWhiteSpace(g.GameKey) ? AllGamesKey : g.GameKey.Trim();
            g.Source ??= "";
            g.Target ??= "";
            g.Note ??= "";
        }

        // Keep exactly one default per role. If no text default is set, prefer an enabled provider that already has
        // a model (so a configured provider is chosen instead of an untouched preset).
        var textDefaults = Providers.Where(p => p.IsDefaultText).ToList();
        if (textDefaults.Count == 0)
        {
            var pick = Providers.FirstOrDefault(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Model))
                       ?? Providers.FirstOrDefault(p => p.Enabled)
                       ?? Providers[0];
            pick.IsDefaultText = true;
        }
        else if (textDefaults.Count > 1)
        {
            var keep = textDefaults.FirstOrDefault(p => p.Enabled && !string.IsNullOrWhiteSpace(p.Model)) ?? textDefaults[0];
            foreach (var p in textDefaults) p.IsDefaultText = ReferenceEquals(p, keep);
        }

        var visionDefaults = Providers.Where(p => p.IsDefaultVision).ToList();
        if (visionDefaults.Count > 1)
        {
            var keep = visionDefaults.FirstOrDefault(p => p.Enabled) ?? visionDefaults[0];
            foreach (var p in visionDefaults) p.IsDefaultVision = ReferenceEquals(p, keep);
        }
        else if (visionDefaults.Count == 0 && Engine.Mode == EngineSettings.ModeVision)
        {
            // Vision mode without an explicit vision default: reuse the text default.
            var textDefault = Providers.FirstOrDefault(p => p.IsDefaultText);
            if (textDefault is not null) textDefault.IsDefaultVision = true;
        }

        Engine.Mode = Engine.Mode is EngineSettings.ModeHybrid or EngineSettings.ModeOcrLlm or EngineSettings.ModeVision ? Engine.Mode : EngineSettings.ModeHybrid;
        Engine.TextBatchSize = Math.Clamp(Engine.TextBatchSize, 1, 30);
        Engine.MaxTokens = Math.Clamp(Engine.MaxTokens, 64, 8192);
        Engine.Temperature = Math.Clamp(Engine.Temperature, 0, 2);
        Engine.RequestTimeoutSec = Math.Clamp(Engine.RequestTimeoutSec, 5, 300);
        Engine.CustomPrompt ??= "";
        Engine.SampleIntervalMs = Math.Clamp(Engine.SampleIntervalMs, 100, 2000);
        Engine.DebounceMs = Math.Clamp(Engine.DebounceMs, 50, 2000);
        Engine.HiFocusThreshold = Math.Clamp(Engine.HiFocusThreshold, 1, 336);
        Engine.HiStableFocusThreshold = Math.Clamp(Engine.HiStableFocusThreshold, 1, 336);
        Engine.ActivityMeanAbs = Math.Clamp(Engine.ActivityMeanAbs, 0.01, 10);
        Engine.OcrPollMaxPerSec = Math.Clamp(Engine.OcrPollMaxPerSec, 0.2, 10);
        Engine.OcrBackoffSec = Math.Clamp(Engine.OcrBackoffSec, 0.2, 10);
        Engine.StableSamples = Math.Clamp(Engine.StableSamples, 1, 8);

        Overlay.FontFamily = string.IsNullOrWhiteSpace(Overlay.FontFamily) ? "Leelawadee UI" : Overlay.FontFamily.Trim();
        Overlay.FontScalePercent = Math.Clamp(Overlay.FontScalePercent, 50, 150);
        Overlay.ShrinkFloorPercent = Math.Clamp(Overlay.ShrinkFloorPercent, 40, 100);
        Overlay.MinFontDip = Math.Clamp(Overlay.MinFontDip, 6, 24);
        Overlay.MaxFontDip = Math.Clamp(Overlay.MaxFontDip, 0, 96);
        Overlay.PadX = Math.Clamp(Overlay.PadX, 0, 12);
        Overlay.PadY = Math.Clamp(Overlay.PadY, 0, 8);
        Overlay.CornerRadius = Math.Clamp(Overlay.CornerRadius, 0, 16);
        Overlay.CardOpacityPercent = Math.Clamp(Overlay.CardOpacityPercent, 20, 100);
        Overlay.FallbackCardColor = NormalizeHex(Overlay.FallbackCardColor, "#101010");
        Overlay.TextColor = NormalizeHex(Overlay.TextColor, "#FFFFFF");

        Hotkeys.ToggleAuto ??= "Ctrl+Alt+T";
        Hotkeys.TranslateNow ??= "Ctrl+Alt+R";
        Hotkeys.VisionOnce ??= "Ctrl+Alt+V";
        Hotkeys.ToggleInspector ??= "Ctrl+Alt+I";
        Hotkeys.ToggleOverlay ??= "Ctrl+Alt+H";

        if (string.IsNullOrWhiteSpace(General.SourceLanguage)) General.SourceLanguage = "en";
        if (string.IsNullOrWhiteSpace(General.TargetLanguage)) General.TargetLanguage = "th";
        General.LastTargetExe ??= "";
    }

    public static bool IsValidHexColor(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    public static string NormalizeHex(string? s, string fallback) =>
        IsValidHexColor(s?.Trim()) ? s!.Trim().ToUpperInvariant() : fallback;

    public ProviderConfig? DefaultTextProvider => Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
    public ProviderConfig? DefaultVisionProvider => Providers.FirstOrDefault(p => p.IsDefaultVision && p.Enabled);
}
