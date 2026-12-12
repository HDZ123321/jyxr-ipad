using Game.Application.Mods;

namespace Game.Tests;

public sealed class BundledModInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "bundled-mod-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void InitializesBundledModsWhenUserModsDirectoryIsEmpty()
    {
        var bundledRoot = Path.Combine(_root, "bundled_mods");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-base"), "jyxr-base", "game");
        File.WriteAllText(Path.Combine(bundledRoot, "jyxr-base", ".DS_Store"), "ignore-me");

        var result = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);

        Assert.Equal(BundledModInstallStatus.Installed, result.Status);
        Assert.Equal(["jyxr-base"], result.InstalledModIds);
        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "mod.json")));
        Assert.False(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", ".DS_Store")));
        Assert.True(BundledModInstaller.HasAnyInstalledMod(dataRoot));
    }

    [Fact]
    public void DoesNotOverwriteExistingUserMods()
    {
        var bundledRoot = Path.Combine(_root, "bundled_mods");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-base"), "jyxr-base", "game");
        var userModDir = Path.Combine(dataRoot.ModsDirectoryPath, "custom-mod");
        CreateValidMod(userModDir, "custom-mod", "game");

        var result = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);

        Assert.Equal(BundledModInstallStatus.AlreadyInitialized, result.Status);
        Assert.Empty(result.InstalledModIds);
        Assert.False(Directory.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base")));
    }

    [Fact]
    public void ReturnsNoBundledModsWhenSourceMissing()
    {
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));

        var result = BundledModInstaller.EnsureInitialized(Path.Combine(_root, "missing"), dataRoot);

        Assert.Equal(BundledModInstallStatus.NoBundledMods, result.Status);
        Assert.Empty(result.InstalledModIds);
        Assert.True(Directory.Exists(dataRoot.ModsDirectoryPath));
    }

    private static void CreateValidMod(string modDirectory, string modId, string modType)
    {
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            $$"""
            {
              "id": "{{modId}}",
              "name": "{{modId}}",
              "version": "1.0.0",
              "type": "{{modType}}",
              "dependencies": [],
              "saveImpact": "structural"
            }
            """);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
