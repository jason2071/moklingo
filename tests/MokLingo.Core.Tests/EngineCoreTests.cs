using MokLingo.Core.Capture;
using MokLingo.Core.Settings;
using MokLingo.Core.Text;
using MokLingo.Core.Translation;

namespace MokLingo.Core.Tests;

public class OcrTextFilterTests
{
    private static List<TextLine> Lines(params string[] texts) =>
        texts.Select((t, i) => new TextLine(t, 10, 10 + i * 30, 100, 20)).ToList();

    [Fact]
    public void Clean_KeepsRealEnglishLabels_AndDropsNumbersVersionsAndGarbage()
    {
        var input = Lines(
            "New Game", "Settings", "ON", "Close Esc",
            "100%", "2.00×", "v1.0.5", "1.00x",
            "Русский", "Япония", "日本語", "简体中文", "한국어", "a", "  ");

        var result = OcrTextFilter.Clean(input, "en");

        Assert.Equal(new[] { "New Game", "Settings", "ON", "Close Esc" }, result.Select(l => l.Text).ToArray());
    }

    [Fact]
    public void Clean_NormalizesWhitespace_AndKeepsPositions()
    {
        var input = new List<TextLine> { new("  Sound   Effects ", 5, 6, 7, 8) };

        var result = OcrTextFilter.Clean(input, "en");

        var line = Assert.Single(result);
        Assert.Equal("Sound Effects", line.Text);
        Assert.Equal(5, line.X);
        Assert.Equal(6, line.Y);
    }

    [Fact]
    public void Clean_AutoMode_KeepsPureAsciiAndPureNonAscii_ButDropsMixedScripts()
    {
        var input = Lines("New Game", "日本語", "a日本E", "100%", "Русский");

        var result = OcrTextFilter.Clean(input, "auto");

        Assert.Equal(new[] { "New Game", "日本語", "Русский" }, result.Select(l => l.Text).ToArray());
    }

    [Theory]
    [InlineData("100%", true)]
    [InlineData("2.00×", true)]
    [InlineData("v1.0.5", true)]
    [InlineData("1.00x", true)]
    [InlineData("x", false)]
    [InlineData("OFF", false)]
    [InlineData("ON", false)]
    [InlineData("x2", false)]
    public void IsNumberLike_DetectsTokensNotWorthTranslating(string text, bool expected)
    {
        Assert.Equal(expected, OcrTextFilter.IsNumberLike(text));
    }
}

public class PromptBuilderTests
{
    [Fact]
    public void BuildSystemPrompt_ContainsLanguagesCustomPromptAndGlossary()
    {
        var prompt = PromptBuilder.BuildSystemPrompt("en", "th", "ใช้โทนสบาย ๆ", new[] { ("Waifus", "สาว ๆ"), ("New Game", "เกมใหม่") });

        Assert.Contains("from English to Thai", prompt);
        Assert.Contains("ใช้โทนสบาย ๆ", prompt);
        Assert.Contains("Waifus => สาว ๆ", prompt);
        Assert.Contains("New Game => เกมใหม่", prompt);
        Assert.Contains("\"items\"", prompt);
    }

    [Fact]
    public void BuildUserContent_IsJsonArrayOfIdAndText()
    {
        var content = PromptBuilder.BuildUserContent(new[] { (0, "New Game"), (1, "Settings") });

        Assert.StartsWith("Translate these lines:\n", content);
        Assert.Contains("{\"id\":0,\"text\":\"New Game\"}", content);
        Assert.Contains("{\"id\":1,\"text\":\"Settings\"}", content);
    }

    [Fact]
    public void ActiveTerms_FilterByGameAndEnabled_AndLongestSourceFirst()
    {
        var glossary = new List<GlossaryEntry>
        {
            new() { GameKey = "*", Source = "Waifus", Target = "สาว ๆ", Enabled = true },
            new() { GameKey = "game.exe", Source = "New Game", Target = "เกมใหม่", Enabled = true },
            new() { GameKey = "other.exe", Source = "Settings", Target = "ตั้งค่า", Enabled = true },
            new() { GameKey = "game.exe", Source = "Disabled", Target = "ปิด", Enabled = false },
            new() { GameKey = "game.exe", Source = "", Target = "ว่าง", Enabled = true },
        };

        var terms = PromptBuilder.ActiveTerms(glossary, "GAME.EXE");

        Assert.Equal(2, terms.Count);
        Assert.Equal(("New Game", "เกมใหม่"), terms[0]); // longest source first
        Assert.Equal(("Waifus", "สาว ๆ"), terms[1]);
    }

    [Fact]
    public void MatchForBatch_MatchesCaseInsensitive_AndRespectsCap()
    {
        var terms = new List<(string Source, string Target)>
        {
            ("New Game", "เกมใหม่"), ("Waifu", "สาว"), ("Unused", "ไม่ใช้"),
        };

        var matched = PromptBuilder.MatchForBatch(terms, new[] { "NEW GAME", "My waifu is here" });

        Assert.Equal(new[] { "New Game", "Waifu" }, matched.Select(m => m.Source).ToArray());
        Assert.Single(PromptBuilder.MatchForBatch(terms, new[] { "New Game", "waifu" }, max: 1));
    }

    [Fact]
    public void GlossaryHash_IsStable_OrderIndependent_AndChangesWithTerms()
    {
        var a = PromptBuilder.GlossaryHash(new[] { ("Waifus", "สาว ๆ"), ("New Game", "เกมใหม่") });
        var b = PromptBuilder.GlossaryHash(new[] { ("new game", "เกมใหม่"), ("Waifus", "สาว ๆ") });
        var c = PromptBuilder.GlossaryHash(new[] { ("Waifus", "สาว"), ("New Game", "เกมใหม่") });

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void BuildVisionPrompt_MentionsTargetLanguageAndJsonShape()
    {
        var prompt = PromptBuilder.BuildVisionPrompt("th", "ข้ามข้อความเล็ก ๆ");

        Assert.Contains("Thai", prompt);
        Assert.Contains("\"boxes\"", prompt);
        Assert.Contains("ข้ามข้อความเล็ก ๆ", prompt);
    }
}

public class LlmResponseParserTests
{
    [Fact]
    public void GetChatContent_HandlesStringAndArrayContentParts()
    {
        const string stringContent = """{"choices":[{"message":{"content":"{\"items\":[]}"}}],"usage":{"total_tokens":12}}""";
        var c1 = LlmResponseParser.GetChatContent(stringContent, out var usage);
        Assert.Equal("{\"items\":[]}", c1);
        Assert.Contains("total_tokens", usage);

        const string arrayContent = """{"choices":[{"message":{"content":[{"type":"text","text":"{\"boxes\":"},{"type":"text","text":"[]}"}]},"finish_reason":"stop"}]}""";
        Assert.Equal("{\"boxes\":[]}", LlmResponseParser.GetChatContent(arrayContent, out _));
        Assert.Equal("stop", LlmResponseParser.GetFinishReason(arrayContent));
    }

    [Fact]
    public void ParseItems_IsLenient_DuplicateIdsKeepLast_ObjectShape_AndCodeFences()
    {
        const string content = "```json\n{\"items\":[{\"id\":0,\"translation\":\"เกมใหม่\"},{\"id\":\"1\",\"translation\":\"ตั้งค่า\"},{\"id\":0,\"translation\":\"เริ่มเกม (แก้)\"}]}\n```";
        var items = LlmResponseParser.ParseItems(content);
        Assert.Equal(2, items.Count);
        Assert.Equal("เริ่มเกม (แก้)", items.Single(i => i.Id == 0).Translation);
        Assert.Equal("ตั้งค่า", items.Single(i => i.Id == 1).Translation);

        var objShape = LlmResponseParser.ParseItems("{\"items\":{\"0\":\"หนึ่ง\",\"2\":\"สาม\"}}");
        Assert.Equal(new[] { 0, 2 }, objShape.Select(i => i.Id).OrderBy(i => i).ToArray());
    }

    [Fact]
    public void ParseItems_ThrowsOnNonJson_SoCallerCanReportIt()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => LlmResponseParser.ParseItems("not json at all"));
    }

    [Fact]
    public void ParseVisionBoxes_ScalesNormalizedCoordinates_ForBoth0to1000And0to1()
    {
        const string content = """{"boxes":[{"text":"New Game","translation":"เกมใหม่","box":[500,500,700,600],"confidence":0.9},{"text":"Settings","translation":"ตั้งค่า","box":[0.1,0.2,0.3,0.25]}]}""";
        var boxes = LlmResponseParser.ParseVisionBoxes(content, 1000, 500);

        Assert.Equal(2, boxes.Count);
        Assert.Equal(500, boxes[0].X);
        Assert.Equal(250, boxes[0].Y);
        Assert.Equal(200, boxes[0].W);
        Assert.Equal(50, boxes[0].H);
        Assert.Equal(0.9, boxes[0].Confidence);

        Assert.Equal(100, boxes[1].X);
        Assert.Equal(100, boxes[1].Y);
        Assert.Equal(200, boxes[1].W);
        Assert.Equal(25, boxes[1].H);
    }
}

public class TranslationCacheTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;

    public TranslationCacheTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "moklingo-cache-tests-" + Guid.NewGuid().ToString("N"));
        _dbPath = Path.Combine(_dir, "cache.db");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* ignore */ }
    }

    [Fact]
    public void PutMany_GetMany_RoundTrip_IsScopedByModelGlossaryAndLanguages()
    {
        using var cache = new TranslationCache(_dbPath);
        cache.PutMany("http://localhost:1235/v1/", "model-a", "en", "th", "g1", new[]
        {
            ("New Game", "เกมใหม่"),
            ("  Settings ", "ตั้งค่า"),
            ("New Game", "เกมใหม่ (แก้)"), // duplicate source: last wins
        });
        Assert.Equal(2, cache.Count());

        var hit = cache.GetMany("http://localhost:1235/v1", "model-a", "en", "th", "g1", new[] { "New Game", "Settings", "Continue" });
        Assert.Equal(2, hit.Count);
        Assert.Equal("เกมใหม่ (แก้)", hit[TranslationCache.SourceHash("New Game")]);
        Assert.Equal("ตั้งค่า", hit[TranslationCache.SourceHash("Settings")]);

        // different model / glossary hash / language / provider -> miss
        Assert.Empty(cache.GetMany("http://localhost:1235/v1", "model-b", "en", "th", "g1", new[] { "New Game" }));
        Assert.Empty(cache.GetMany("http://localhost:1235/v1", "model-a", "en", "th", "g2", new[] { "New Game" }));
        Assert.Empty(cache.GetMany("http://localhost:1235/v1", "model-a", "en", "en", "g1", new[] { "New Game" }));
        Assert.Empty(cache.GetMany("http://other/v1", "model-a", "en", "th", "g1", new[] { "New Game" }));

        // upsert overwrites
        cache.PutMany("http://localhost:1235/v1", "model-a", "en", "th", "g1", new[] { ("New Game", "เริ่มเกม") });
        var updated = cache.GetMany("http://localhost:1235/v1", "model-a", "en", "th", "g1", new[] { "New Game" });
        Assert.Equal("เริ่มเกม", updated[TranslationCache.SourceHash("New Game")]);

        Assert.Equal(2, cache.Clear());
        Assert.Equal(0, cache.Count());
    }

    [Fact]
    public void SourceHash_IsOcrNoiseTolerant_CaseSpaceAndPunctuationInsensitive()
    {
        Assert.Equal(TranslationCache.SourceHash("New  Game"), TranslationCache.SourceHash(" New Game "));
        Assert.Equal(TranslationCache.SourceHash("New Game"), TranslationCache.SourceHash("new game."));
        Assert.Equal(TranslationCache.SourceHash("Horoy; Waifus>."), TranslationCache.SourceHash("horoy waifus"));
        Assert.Equal(TranslationCache.SourceHash("Settings"), TranslationCache.SourceHash("Settings!"));
        Assert.NotEqual(TranslationCache.SourceHash("New Game"), TranslationCache.SourceHash("New Games"));
        Assert.Equal("", TranslationCache.SourceHash("   "));
        Assert.Equal("", TranslationCache.SourceHash("---"));
    }

    [Fact]
    public void GetScope_ReturnsOnlyEntriesOfThatScope()
    {
        using var cache = new TranslationCache(_dbPath);
        cache.PutMany("http://localhost:1235/v1", "model-a", "en", "th", "g1", new[] { ("New Game", "เกมใหม่"), ("Quit", "ออก") });
        cache.PutMany("http://localhost:1235/v1", "model-a", "en", "th", "g2", new[] { ("Settings", "ตั้งค่า") });
        cache.PutMany("http://localhost:1235/v1", "model-b", "en", "th", "g1", new[] { ("Memories", "ความทรงจำ") });

        var scope = cache.GetScope("http://localhost:1235/v1/", "model-a", "en", "th", "g1");

        Assert.Equal(2, scope.Count);
        Assert.Contains(scope, s => s.SourceText == "New Game" && s.Translation == "เกมใหม่");
        Assert.Contains(scope, s => s.SourceText == "Quit" && s.Translation == "ออก");
    }
}

public class OcrVariantMatchingTests
{
    [Theory]
    [InlineData("Horoy; Waifus>.", "horoywaifus")]
    [InlineData("  New   Game!! ", "newgame")]
    [InlineData("Close I Esc", "closeiesc")]
    [InlineData("Settings.", "settings")]
    [InlineData("日本語", "日本語")]
    [InlineData("", "")]
    [InlineData("---", "")]
    public void CacheKey_KeepsLettersDigitsAndCombiningMarks(string input, string expected)
    {
        Assert.Equal(expected, TextNormalizer.CacheKey(input));
    }

    [Fact]
    public void CacheKey_KeepsCombiningMarks_DistinctFromBaseCharacter()
    {
        // decomposed dakuten must not collapse onto the unvoiced kana
        Assert.NotEqual(TextNormalizer.CacheKey("か"), TextNormalizer.CacheKey("か\u3099"));
        Assert.Equal("か\u3099", TextNormalizer.CacheKey("か\u3099"));
    }

    [Theory]
    [InlineData("horoywaifus", "hornywaifus", true)]      // one wrong character
    [InlineData("setings", "settings", true)]             // missing letter inside the word
    [InlineData("closeiesc", "closeesc", true)]           // "Close I Esc" vs "Close Esc"
    [InlineData("lustislandvillagehomywaifus", "lustislandvillagehornywaifus", true)]
    [InlineData("horoywaifus", "horoywaifus", true)]
    [InlineData("horoywaifuss", "horoywaifus", false)]    // trailing letter overlaps with plural forms: safer to miss
    [InlineData("newgame", "newgames", false)]            // plural is a different label
    [InlineData("startgame", "startgames", false)]
    [InlineData("settings", "setting", false)]
    [InlineData("potion", "potions", false)]
    [InlineData("on", "off", false)]                      // too short for fuzzy
    [InlineData("game", "games", false)]                  // too short for fuzzy
    [InlineData("settings", "continue", false)]           // different words
    [InlineData("newgame", "game", false)]                // too different in length
    public void IsFuzzyMatch_MatchesSmallOcrErrors_ForLongKeysOnly(string a, string b, bool expected)
    {
        Assert.Equal(expected, TextNormalizer.IsFuzzyMatch(a, b));
    }

    [Fact]
    public void Similarity_IsNormalizedLevenshtein()
    {
        Assert.Equal(1.0, TextNormalizer.Similarity("abc", "abc"));
        Assert.Equal(0.0, TextNormalizer.Similarity("abc", ""));
        Assert.Equal(1.0, TextNormalizer.Similarity("", ""));
        Assert.Equal(2.0 / 3.0, TextNormalizer.Similarity("abc", "abd"), 6);
        Assert.True(TextNormalizer.Similarity("horoywaifus", "hornywaifus") > 0.9);
    }
}

public class FrameDiffTests
{
    private static byte[] Frame(int w, int h, byte gray)
    {
        var bgra = new byte[w * h * 4];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = gray;
            bgra[i + 1] = gray;
            bgra[i + 2] = gray;
            bgra[i + 3] = 255;
        }
        return bgra;
    }

    private static byte[] Thumb(int fill) => Enumerable.Repeat((byte)fill, FrameDiff.ThumbCount).ToArray();

    [Fact]
    public void Compare_IdenticalFrames_IsZero()
    {
        var d = FrameDiff.Compare(Thumb(100), Thumb(100));
        Assert.Equal(0, d.MeanAbs);
        Assert.Equal(0, d.ChangedPixels);
        Assert.Equal(0, d.FocusMax);
    }

    [Fact]
    public void Compare_FullScreenChange_HitsMaximumFocus()
    {
        var d = FrameDiff.Compare(Thumb(40), Thumb(200), 45);
        Assert.Equal(FrameDiff.FocusWinArea, d.FocusMax);
        Assert.Equal(FrameDiff.ThumbCount, d.ChangedPixels);
    }

    [Fact]
    public void Compare_ScatteredShimmer_HasHighChangedCountButLowFocus()
    {
        var a = Thumb(100);
        var b = Thumb(100);
        for (int i = 0; i < b.Length; i += 10) b[i] = 180; // every 10th cell across the whole screen

        var d = FrameDiff.Compare(a, b, 45);

        Assert.True(d.ChangedPixels >= 1400);
        Assert.True(d.FocusMax < 60, $"scattered changes must not look focused (was {d.FocusMax})");
    }

    [Fact]
    public void UpdateStable_RequiresPersistentChange_AndIgnoresMovingShimmer()
    {
        var reference = Thumb(100);
        var counts = new int[FrameDiff.ThumbCount];

        // persistent change in the first 10x10 cells
        var changed = Thumb(100);
        for (int y = 0; y < 10; y++)
            for (int x = 0; x < 10; x++)
                changed[y * FrameDiff.ThumbW + x] = 200;

        var first = FrameDiff.UpdateStable(reference, changed, counts, samplesNeeded: 2, pixelDelta: 45);
        Assert.Equal(0, first.StableCells); // needs 2 consecutive samples

        var second = FrameDiff.UpdateStable(reference, changed, counts, samplesNeeded: 2, pixelDelta: 45);
        Assert.Equal(100, second.StableCells);
        Assert.True(second.StableFocus >= 100);

        // moving shimmer: sample A changes cells {0..49}, sample B changes disjoint cells {50..99}
        var shimA = Thumb(100);
        var shimB = Thumb(100);
        for (int i = 0; i < 50; i++) shimA[i] = 220;
        for (int i = 50; i < 100; i++) shimB[i] = 220;
        var shimCounts = new int[FrameDiff.ThumbCount];
        FrameDiff.UpdateStable(reference, shimA, shimCounts, 2, 45);
        var shim = FrameDiff.UpdateStable(reference, shimB, shimCounts, 2, 45);
        Assert.Equal(0, shim.StableCells);
    }

    [Fact]
    public void Thumb_DownscalesLuminance_AndDetectsHalfScreenChange()
    {
        int w = 320, h = 180;
        var normal = FrameDiff.Thumb(Frame(w, h, 90), w, h);
        Assert.All(normal, v => Assert.InRange(v, 88, 92));

        var frame = Frame(w, h, 90);
        for (int y = 0; y < h; y++)
            for (int x = w / 2; x < w; x++)
            {
                int i = (y * w + x) * 4;
                frame[i] = frame[i + 1] = frame[i + 2] = 240;
            }
        var half = FrameDiff.Thumb(frame, w, h);
        var d = FrameDiff.Compare(normal, half, 45);

        Assert.True(d.MeanAbs > 30);
        Assert.Equal(FrameDiff.FocusWinArea, d.FocusMax); // a 24x14 window fits entirely in the changed half
    }
}
