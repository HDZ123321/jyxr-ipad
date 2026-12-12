using Game.Application.Mods;
using Game.Content.Loading;

namespace Game.Tests;

public sealed class WanqianResourcePackTests
{
    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "mods", "jyxr-base")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing mods/jyxr-base.");
    }

    [Fact]
    public void WanqianResourcePack_LoadsWithBaseModAndResolvesAllRegisteredMedia()
    {
        var repoRoot = FindRepoRoot();
        var dataRoot = new ProjectDataRoot(repoRoot);
        var discovery = new ModRegistry(dataRoot).DiscoverModsWithDiagnostics();

        Assert.Empty(discovery.Failures);
        var wanqianMod = Assert.Single(discovery.Mods, static mod => mod.ModId == "jyxr-wanqian");
        Assert.Equal(ModType.Addon, wanqianMod.Manifest.Type);
        Assert.Equal(SaveImpact.None, wanqianMod.Manifest.SaveImpact);
        Assert.True(File.Exists(Path.Combine(wanqianMod.ModDirectoryPath, "poster.jpg")));

        var loadout = new ModLoadoutResolver(discovery.Mods).Resolve("jyxr-base", ["jyxr-wanqian"]);
        var contentInputs = loadout.ModsInLoadOrder
            .Select(static mod => new ModContentInput(mod.ModId, mod.ModDirectoryPath, Required: mod.Manifest.Type == ModType.Game))
            .ToArray();

        var loaded = new JsonContentLoader().LoadModContent(contentInputs);
        var catalog = new ExternalMediaCatalog(loadout.ModsInLoadOrder.Select(static mod => mod.ModDirectoryPath));

        var wanqianPortraits = loaded.Repository.GetResourcesByGroup("头像")
            .Where(static r => r.Id.StartsWith("头像.万千.", StringComparison.Ordinal))
            .ToArray();
        var wanqianMusics = loaded.Repository.GetResourcesByGroup("音乐")
            .Where(static r => r.Id.StartsWith("音乐.万千.", StringComparison.Ordinal))
            .ToArray();
        var wanqianItems = loaded.Repository.GetResourcesByGroup("物品")
            .Where(static r => r.Id.StartsWith("物品.万千.", StringComparison.Ordinal))
            .ToArray();
        var wanqianIcons = loaded.Repository.GetResourcesByGroup("图标")
            .Where(static r => r.Id.StartsWith("图标.万千.", StringComparison.Ordinal))
            .ToArray();
        var wanqianMaps = loaded.Repository.GetResourcesByGroup("地图")
            .Where(static r => r.Id.StartsWith("地图.万千.", StringComparison.Ordinal))
            .ToArray();
        var wanqianBattleBgs = loaded.Repository.GetResourcesByGroup("战斗背景")
            .Where(static r => r.Id.StartsWith("战斗背景.万千.", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(511, wanqianPortraits.Length);
        Assert.Equal(33, wanqianMusics.Length);
        Assert.Equal(135, wanqianItems.Length);
        Assert.Equal(16, wanqianIcons.Length);
        Assert.Equal(75, wanqianMaps.Length);
        Assert.Equal(2, wanqianBattleBgs.Length);

        var selectablePortraits = new HashSet<string>(loaded.Config.SelectablePortraitIds, StringComparer.Ordinal);
        foreach (var portrait in wanqianPortraits)
        {
            Assert.Contains(portrait.Id, selectablePortraits);
        }

        var randomBattleMusics = new HashSet<string>(loaded.Config.RandomBattleMusics, StringComparer.Ordinal);
        foreach (var music in wanqianMusics)
        {
            Assert.Contains(music.Id, randomBattleMusics);
        }

        foreach (var resource in wanqianPortraits.Concat(wanqianItems).Concat(wanqianIcons).Concat(wanqianMaps).Concat(wanqianBattleBgs))
        {
            var resolution = MediaReferenceResolver.Resolve(resource.Id, MediaAssetKind.Texture, loaded.Repository);
            Assert.True(resolution.IsSuccess, $"Texture resource '{resource.Id}' failed to resolve: {resolution.Error}");
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, MediaAssetKind.Texture);
            var filePath = catalog.Resolve(candidates);
            Assert.NotNull(filePath);
            Assert.True(File.Exists(filePath), $"Resolved texture file missing: {filePath}");
        }

        foreach (var resource in wanqianMusics)
        {
            var resolution = MediaReferenceResolver.Resolve(resource.Id, MediaAssetKind.Audio, loaded.Repository);
            Assert.True(resolution.IsSuccess, $"Audio resource '{resource.Id}' failed to resolve: {resolution.Error}");
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(resolution.AssetPath!, MediaAssetKind.Audio);
            var filePath = catalog.Resolve(candidates);
            Assert.NotNull(filePath);
            Assert.True(File.Exists(filePath), $"Resolved audio file missing: {filePath}");
        }
    }
}
