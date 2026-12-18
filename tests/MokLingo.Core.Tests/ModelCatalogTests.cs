using MokLingo.Core.Settings;

namespace MokLingo.Core.Tests;

public class ModelCatalogTests
{
    [Fact]
    public void Parse_OpenRouterLikeResponse_KeepsTextOutputModels_SortsByDisplayName_AndDedupes()
    {
        const string json = """
        {
          "data": [
            { "id": "z/zeta", "name": "Zeta: Zeta Large", "context_length": 128000, "created": 5, "architecture": { "output_modalities": ["text"] } },
            { "id": "a/alpha", "name": "Alpha: Alpha One", "context_length": 2000000, "architecture": { "output_modalities": ["text"] } },
            { "id": "m/image", "name": "Mid: Image Only", "architecture": { "output_modalities": ["image"] } },
            { "id": "m/audio", "name": "Mid: Audio Chat", "architecture": { "output_modalities": ["text", "audio"] } },
            { "id": "m/video", "name": "Mid: Video Out", "architecture": { "output_modalities": ["video"] } },
            { "id": "a/alpha", "name": "Duplicate Alpha" },
            { "id": "   ", "name": "blank id" },
            { "id": "b/beta", "name": "" }
          ]
        }
        """;

        var models = ModelCatalog.ParseOpenAiModels(json);

        Assert.Equal(new[] { "a/alpha", "b/beta", "m/audio", "z/zeta" }, models.Select(m => m.Id).ToArray());
        var alpha = models[0];
        Assert.Equal("Alpha: Alpha One", alpha.DisplayName); // first occurrence wins
        Assert.Equal("2M ctx", alpha.ContextText);
        Assert.Equal("128K ctx", models[3].ContextText);
        Assert.Equal("b/beta", models[1].DisplayName); // no name -> id
        Assert.Equal("", models[1].ContextText);
    }

    [Fact]
    public void Parse_PlainOpenAiList_DropsEmbeddingAndSpeechModelsByHeuristic_AndSorts()
    {
        const string json = """
        {
          "data": [
            { "id": "text-embedding-nomic-embed-text-v1.5", "object": "model" },
            { "id": "google/gemma-4-e4b", "object": "model" },
            { "id": "whisper-large-v3" },
            { "id": "qwen3:8b" },
            { "id": "nomic-embed-text" },
            { "id": "kokoro-tts" }
          ]
        }
        """;

        var models = ModelCatalog.ParseOpenAiModels(json);

        Assert.Equal(new[] { "google/gemma-4-e4b", "qwen3:8b" }, models.Select(m => m.Id).ToArray());
    }

    [Fact]
    public void Parse_InvalidOrEmptyBody_ReturnsEmptyList()
    {
        Assert.Empty(ModelCatalog.ParseOpenAiModels("""{ "data": [] }"""));
        Assert.Empty(ModelCatalog.ParseOpenAiModels("""{ "object": "list" }"""));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => ModelCatalog.ParseOpenAiModels("not json"));
    }

    [Fact]
    public void Filter_TokenSearch_MatchesNameAndId_MultiToken_AndKeepsOrder()
    {
        var models = new List<ModelInfo>
        {
            new("anthropic/claude-fable-5.2", "Anthropic: Claude Fable 5.2", 200000),
            new("deepseek/deepseek-v4.1-flash-1214", "DeepSeek: DeepSeek V4.1 Flash 1214", 131072),
            new("google/gemini-3-flash", "Google: Gemini 3 Flash", 1048576),
        };

        Assert.Equal(1, ModelCatalog.Filter(models, "claude").Single().Id == "anthropic/claude-fable-5.2" ? 1 : 0);
        Assert.Equal(2, ModelCatalog.Filter(models, "flash").Count);
        Assert.Equal("google/gemini-3-flash", ModelCatalog.Filter(models, "gemini flash").Single().Id);
        Assert.Equal("deepseek/deepseek-v4.1-flash-1214", ModelCatalog.Filter(models, "DEEPSEEK/deepseek-v4").Single().Id);
        Assert.Equal("anthropic/claude-fable-5.2", ModelCatalog.Filter(models, "anthropic 5.2").Single().Id);
        Assert.Equal(3, ModelCatalog.Filter(models, "").Count);
        Assert.Equal(3, ModelCatalog.Filter(models, null).Count);
        Assert.Empty(ModelCatalog.Filter(models, "zzz-not-there"));
    }

    [Fact]
    public void SortForDisplay_IsCaseInsensitive_AndDedupesById()
    {
        var sorted = ModelCatalog.SortForDisplay(new[]
        {
            new ModelInfo("b/two", "beta: Two"),
            new ModelInfo("A/one", "Alpha: One"),
            new ModelInfo("a/one", "Alpha duplicate"),
            new ModelInfo("c/three", "beta: Three"),
            new ModelInfo(""),
        });

        // First occurrence of a duplicate id wins ("A/one"), then display names sort case-insensitively:
        // "Alpha: One", "beta: Three", "beta: Two".
        Assert.Equal(new[] { "A/one", "c/three", "b/two" }, sorted.Select(m => m.Id).ToArray());
    }

    [Theory]
    [InlineData(1_048_576, "1M ctx")]
    [InlineData(200_000, "200K ctx")]
    [InlineData(128_000, "128K ctx")]
    [InlineData(512, "512 ctx")]
    [InlineData(null, "")]
    public void ContextText_FormatsCompactly(int? ctx, string expected)
    {
        Assert.Equal(expected, new ModelInfo("x", "", ctx).ContextText);
    }
}
