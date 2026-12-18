using System.Collections.ObjectModel;
using MokLingo.Core.Settings;

namespace MokLingo.Core.Tests;

public class AppSettingsTests
{
    [Fact]
    public void CreateDefault_HasPresetProviders_AndExpectedDefaults()
    {
        var s = AppSettings.CreateDefault();

        Assert.Equal(3, s.Providers.Count);
        Assert.Equal("lmstudio", s.DefaultTextProvider?.Id);
        Assert.Equal("lmstudio", s.DefaultVisionProvider?.Id);
        Assert.Equal("http://localhost:1235/v1", s.Providers.Single(p => p.Id == "lmstudio").BaseUrl);
        Assert.Equal("https://openrouter.ai/api/v1", s.Providers.Single(p => p.Id == "openrouter").BaseUrl);
        Assert.Equal("http://localhost:11434/v1", s.Providers.Single(p => p.Id == "ollama").BaseUrl);
        Assert.All(s.Providers, p => Assert.True(p.IsPreset));

        Assert.Equal("en", s.General.SourceLanguage);
        Assert.Equal("th", s.General.TargetLanguage);
        Assert.Equal(EngineSettings.ModeHybrid, s.Engine.Mode);
        Assert.Equal(10, s.Engine.TextBatchSize);
        Assert.Equal(100, s.Engine.HiFocusThreshold);
        Assert.Equal(100, s.Engine.HiStableFocusThreshold);
        Assert.Equal(100, s.Overlay.FontScalePercent);
        Assert.Equal(72, s.Overlay.ShrinkFloorPercent);
        Assert.Equal("Leelawadee UI", s.Overlay.FontFamily);
        Assert.Equal("Ctrl+Alt+T", s.Hotkeys.ToggleAuto);
        Assert.Equal("Ctrl+Alt+H", s.Hotkeys.ToggleOverlay);
    }

    [Fact]
    public void RoundTrip_PreservesAllSections()
    {
        var s = AppSettings.CreateDefault();
        s.General.TargetLanguage = "en";
        s.General.HideOverlayWhenNotForeground = false;
        s.Engine.Mode = EngineSettings.ModeVision;
        s.Engine.TextBatchSize = 7;
        s.Engine.CustomPrompt = "ใช้โทนสบาย ๆ";
        s.Overlay.FontScalePercent = 112;
        s.Overlay.FallbackCardColor = "#0a0a0a";
        s.Overlay.CardOpacityPercent = 85;
        s.Overlay.SampleBackground = false;
        s.Overlay.AutoTextColor = false;
        s.Overlay.TextColor = "#ffee00";
        s.Hotkeys.ToggleAuto = "Ctrl+Shift+F9";
        s.Providers.Add(new ProviderConfig
        {
            Id = "custom-abc123",
            Name = "My API",
            BaseUrl = "https://example.com/v1",
            Model = "m1",
            VisionModel = "m2",
        });
        s.Glossary.Add(new GlossaryEntry { GameKey = "LustIslandVillage.exe", Source = "Waifus", Target = "สาว ๆ", Note = "คำเรียกในเกม" });

        var json = SettingsStore.Serialize(s);
        var back = SettingsStore.Deserialize(json);

        Assert.NotNull(back);
        Assert.Equal("en", back!.General.TargetLanguage);
        Assert.False(back.General.HideOverlayWhenNotForeground);
        Assert.Equal(EngineSettings.ModeVision, back.Engine.Mode);
        Assert.Equal(7, back.Engine.TextBatchSize);
        Assert.Equal("ใช้โทนสบาย ๆ", back.Engine.CustomPrompt);
        Assert.Equal(112, back.Overlay.FontScalePercent);
        Assert.Equal("#0A0A0A", back.Overlay.FallbackCardColor);
        Assert.Equal(85, back.Overlay.CardOpacityPercent);
        Assert.False(back.Overlay.SampleBackground);
        Assert.False(back.Overlay.AutoTextColor);
        Assert.Equal("#FFEE00", back.Overlay.TextColor);
        Assert.Equal("Ctrl+Shift+F9", back.Hotkeys.ToggleAuto);

        Assert.Equal(4, back.Providers.Count);
        var custom = back.Providers.Single(p => p.Id == "custom-abc123");
        Assert.Equal("My API", custom.Name);
        Assert.Equal("https://example.com/v1", custom.BaseUrl);
        Assert.Equal("m1", custom.Model);
        Assert.Equal("m2", custom.EffectiveVisionModel);
        Assert.False(custom.IsPreset);
        Assert.Equal("lmstudio", back.DefaultTextProvider?.Id);

        var g = Assert.Single(back.Glossary);
        Assert.Equal("LustIslandVillage.exe", g.GameKey);
        Assert.Equal("สาว ๆ", g.Target);
        Assert.Equal("คำเรียกในเกม", g.Note);
    }

    [Fact]
    public void SaveAndLoad_FileOnDisk_RoundTrips_AndLeavesNoTempFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moklingo-tests-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var s = AppSettings.CreateDefault();
            s.General.SourceLanguage = "auto";
            SettingsStore.Save(path, s);

            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".tmp"));

            var back = SettingsStore.Load(path);
            Assert.Equal("auto", back.General.SourceLanguage);
            Assert.Equal(3, back.Providers.Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Normalize_ClampsInvalidValues_AndRestoresPresets()
    {
        var s = new AppSettings
        {
            Providers = new ObservableCollection<ProviderConfig>(),
            Engine = new EngineSettings { Mode = "bogus", TextBatchSize = 999, Temperature = 9, HiFocusThreshold = 10000, StableSamples = 0, CustomPrompt = null! },
            Overlay = new OverlaySettings { FontScalePercent = 999, ShrinkFloorPercent = 1, CardOpacityPercent = 0, FallbackCardColor = "nope", TextColor = "#abc", FontFamily = "" },
            General = new GeneralSettings { SourceLanguage = "", TargetLanguage = "" },
            Hotkeys = new HotkeySettings { ToggleAuto = null! },
        };

        s.Normalize();

        Assert.Equal(3, s.Providers.Count);
        Assert.Equal("lmstudio", s.Providers[0].Id);
        Assert.True(s.Providers[0].IsDefaultText);
        Assert.Equal(EngineSettings.ModeHybrid, s.Engine.Mode);
        Assert.Equal(30, s.Engine.TextBatchSize);
        Assert.Equal(2, s.Engine.Temperature);
        Assert.Equal(336, s.Engine.HiFocusThreshold);
        Assert.Equal(1, s.Engine.StableSamples);
        Assert.Equal("", s.Engine.CustomPrompt);
        Assert.Equal(150, s.Overlay.FontScalePercent);
        Assert.Equal(40, s.Overlay.ShrinkFloorPercent);
        Assert.Equal(20, s.Overlay.CardOpacityPercent);
        Assert.Equal("#101010", s.Overlay.FallbackCardColor);
        Assert.Equal("#FFFFFF", s.Overlay.TextColor);
        Assert.Equal("Leelawadee UI", s.Overlay.FontFamily);
        Assert.Equal("en", s.General.SourceLanguage);
        Assert.Equal("th", s.General.TargetLanguage);
        Assert.Equal("Ctrl+Alt+T", s.Hotkeys.ToggleAuto);
    }

    [Fact]
    public void Normalize_KeepsExactlyOneTextDefault()
    {
        var s = AppSettings.CreateDefault();
        foreach (var p in s.Providers) p.IsDefaultText = true;
        s.Normalize();
        Assert.Single(s.Providers, p => p.IsDefaultText);
    }

    [Fact]
    public void Normalize_NoTextDefault_PrefersEnabledProviderThatHasAModel()
    {
        var s = AppSettings.CreateDefault();
        foreach (var p in s.Providers) p.IsDefaultText = false;
        s.Providers.Single(p => p.Id == "openrouter").Model = "anthropic/claude-fable-5";

        s.Normalize();

        Assert.Equal("openrouter", s.Providers.Single(p => p.IsDefaultText).Id);
    }

    [Fact]
    public void Normalize_VisionModeWithoutVisionDefault_ReusesTextDefault()
    {
        var s = AppSettings.CreateDefault();
        s.Providers.Single(p => p.Id == "lmstudio").IsDefaultVision = false;
        s.Engine.Mode = EngineSettings.ModeVision;

        s.Normalize();

        Assert.Equal("lmstudio", s.Providers.Single(p => p.IsDefaultVision).Id);
    }

    [Fact]
    public void Load_MissingOrCorruptFile_ReturnsDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moklingo-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");

            var fromMissing = SettingsStore.Load(path);
            Assert.Equal(3, fromMissing.Providers.Count);
            Assert.Equal("en", fromMissing.General.SourceLanguage);

            File.WriteAllText(path, "{ this is not json !!");
            var fromCorrupt = SettingsStore.Load(path);
            Assert.Equal(3, fromCorrupt.Providers.Count);
            Assert.Equal("th", fromCorrupt.General.TargetLanguage);
            Assert.True(File.Exists(path + ".corrupt"));
            Assert.Equal("{ this is not json !!", File.ReadAllText(path + ".corrupt"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

public class HotkeyUtilTests
{
    [Theory]
    [InlineData("ctrl+alt+t", "Ctrl+Alt+T")]
    [InlineData("Alt + Ctrl + T", "Ctrl+Alt+T")]
    [InlineData("control+shift+f5", "Ctrl+Shift+F5")]
    [InlineData("win+printscreen", "Win+PrintScreen")]
    [InlineData("Shift+1", "Shift+1")]
    [InlineData("ctrl+alt+win+space", "Ctrl+Alt+Win+Space")]
    [InlineData("Ctrl+Ctrl+R", "Ctrl+R")]
    public void TryNormalize_ValidInputs(string input, string expected)
    {
        Assert.True(HotkeyUtil.TryNormalize(input, out var norm, out var error), error);
        Assert.Equal(expected, norm);
    }

    [Theory]
    [InlineData("")]
    [InlineData("T")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Alt+Nope")]
    [InlineData("Hyper+T")]
    [InlineData("Ctrl+F13")]
    [InlineData("Ctrl+ก")]
    public void TryNormalize_InvalidInputs(string input)
    {
        Assert.False(HotkeyUtil.TryNormalize(input, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void ValidateAll_NormalizesInPlace_AndReportsDuplicatesAndInvalid()
    {
        var h = new HotkeySettings
        {
            ToggleAuto = "alt+ctrl+r",
            TranslateNow = "Ctrl+Alt+R",
            VisionOnce = "Ctrl+Alt+V",
            ToggleInspector = "bad",
            ToggleOverlay = "Ctrl+Alt+H",
        };

        var errors = HotkeyUtil.ValidateAll(h);

        Assert.Equal("Ctrl+Alt+R", h.ToggleAuto);
        Assert.Equal("Ctrl+Alt+V", h.VisionOnce);
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("ซ้ำ"));
        Assert.Contains(errors, e => e.Contains("Inspector"));
    }
}
