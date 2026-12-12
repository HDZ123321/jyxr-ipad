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

    [Fact]
    public void CopiesReadOnlyBundledFilesAsWritableInUserModsDirectory()
    {
        var bundledRoot = Path.Combine(_root, "app-bundle", "bundled_mods");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        var sourceModDir = Path.Combine(bundledRoot, "jyxr-base");
        CreateValidMod(sourceModDir, "jyxr-base", "game");
        var sourceManifest = Path.Combine(sourceModDir, "mod.json");
        File.SetAttributes(sourceManifest, File.GetAttributes(sourceManifest) | FileAttributes.ReadOnly);

        try
        {
            var result = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);

            Assert.Equal(BundledModInstallStatus.Installed, result.Status);
            var copiedManifest = Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "mod.json");
            Assert.True(File.Exists(copiedManifest));
            Assert.False(File.GetAttributes(copiedManifest).HasFlag(FileAttributes.ReadOnly));
        }
        finally
        {
            File.SetAttributes(sourceManifest, FileAttributes.Normal);
        }
    }

    [Fact]
    public void ProbeBundledModsDirectoryRespectsPriorityDeduplicatesAndSkipsRelativePaths()
    {
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        var primaryBase = Path.Combine(_root, "bundle-primary");
        var fallbackBase = Path.Combine(_root, "bundle-fallback");
        var primaryBundled = Path.Combine(primaryBase, "bundled_mods");
        var fallbackBundled = Path.Combine(fallbackBase, "bundled_mods");
        Directory.CreateDirectory(primaryBundled);
        Directory.CreateDirectory(fallbackBundled);

        var probe = BundledModInstaller.ProbeBundledModsDirectory(
            dataRoot,
            [null, "", "   ", "relative/path", primaryBase + Path.DirectorySeparatorChar, primaryBase, fallbackBase]);

        Assert.Equal(Path.GetFullPath(primaryBundled), probe.ResolvedPath);
        Assert.Single(probe.ProbedPaths);
        Assert.Null(probe.DiagnosticError);
    }

    [Fact]
    public void ProbeBundledModsDirectoryPrefersBundledModsOverSiblingModsAndExcludesUserMods()
    {
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        Directory.CreateDirectory(dataRoot.ModsDirectoryPath);
        var siblingBase = Path.Combine(_root, "exe-dir");
        var siblingMods = Path.Combine(siblingBase, "mods");
        Directory.CreateDirectory(siblingMods);

        var missingBundleBase = Path.Combine(_root, "missing-bundle");
        var probeSibling = BundledModInstaller.ProbeBundledModsDirectory(
            dataRoot,
            [missingBundleBase, missingBundleBase + Path.DirectorySeparatorChar],
            siblingModBaseDirectories: [dataRoot.Path, siblingBase]);

        Assert.Equal(Path.GetFullPath(siblingMods), probeSibling.ResolvedPath);
        Assert.Equal(2, probeSibling.ProbedPaths.Count);
        Assert.DoesNotContain(Path.GetFullPath(dataRoot.ModsDirectoryPath), probeSibling.ProbedPaths);

        var probeDiagnostic = BundledModInstaller.ProbeBundledModsDirectory(
            dataRoot,
            [missingBundleBase],
            siblingModBaseDirectories: [dataRoot.Path],
            diagnosticError: "CoreFoundation unavailable");

        Assert.Null(probeDiagnostic.ResolvedPath);
        Assert.Equal("CoreFoundation unavailable", probeDiagnostic.DiagnosticError);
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
