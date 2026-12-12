using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed class AotJsonSerializationTests
{
    [Fact]
    public void SharedJsonOptionsUseSourceGenerationWithoutReflectionEnumFactory()
    {
        var contentJson = (JsonSerializerOptions?)typeof(JsonContentLoader)
            .GetProperty("ContentJson", BindingFlags.Static | BindingFlags.NonPublic)
            ?.GetValue(null);

        Assert.NotNull(contentJson);
        AssertSourceGeneratedOnly(GameJson.Default);
        AssertSourceGeneratedOnly(GameApplicationJson.Default);
        AssertSourceGeneratedOnly(contentJson);
    }

    [Fact]
    public void RepositoryModsLoadViaSourceGeneratedManifestDeserializer()
    {
        var repositoryRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var dataRoot = ProjectDataRoot.FromPath(repositoryRoot);

        var discovery = new ModRegistry(dataRoot).DiscoverModsWithDiagnostics();

        Assert.Empty(discovery.Failures);
        Assert.Contains(discovery.Mods, static mod => mod.ModId == "jyxr-base" && mod.Manifest.Type == ModType.Game);
        Assert.Contains(discovery.Mods, static mod => mod.ModId == "jyxr-maze-direct-exits" && mod.Manifest.Type == ModType.Addon);
        Assert.Contains(discovery.Mods, static mod => mod.ModId == "jyxr-xuanming-shenzhang" && mod.Manifest.Type == ModType.Addon);
    }

    [Fact]
    public void SourceGeneratedOptionsPreserveUnicodeAndInitPropertyDefaults()
    {
        var config = JsonSerializer.Deserialize<GameConfig>("{}", GameJson.Default);

        Assert.NotNull(config);
        Assert.Equal("音乐.武侠回忆", config.MainMenuMusic);
        Assert.Equal(["主角"], config.InitialPartyCharacterIds);

        var manifestJson = JsonSerializer.Serialize(
            new ModManifest(
                "jyxr-base",
                "金庸群侠传XR",
                "1.0.0",
                ModType.Game,
                SaveImpact.Structural,
                Dependencies: []),
            GameApplicationJson.Default);

        Assert.Contains("金庸群侠传XR", manifestJson);
        Assert.Contains("\"game\"", manifestJson);
        Assert.Contains("\"structural\"", manifestJson);
    }

    private static void AssertSourceGeneratedOnly(JsonSerializerOptions options)
    {
        Assert.NotNull(options.TypeInfoResolver);
        Assert.DoesNotContain(options.Converters, static converter => converter.GetType() == typeof(JsonStringEnumConverter));
        Assert.DoesNotContain(options.TypeInfoResolverChain, static resolver => resolver is DefaultJsonTypeInfoResolver);
    }
}
