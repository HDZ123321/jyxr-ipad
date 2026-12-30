using System.IO.Compression;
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

    [Fact]
    public void InstallsMissingBundledGameModWhenOnlyAddonExistsInUserMods()
    {
        var bundledRoot = Path.Combine(_root, "bundled_mods");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-base"), "jyxr-base", "game");
        CreateValidMod(Path.Combine(bundledRoot, "addon-a"), "addon-a", "addon");
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "addon-a"), "addon-a", "addon");

        Assert.False(BundledModInstaller.HasAnyInstalledMod(dataRoot));

        var result = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);

        Assert.Equal(BundledModInstallStatus.Installed, result.Status);
        Assert.Equal(["jyxr-base"], result.InstalledModIds);
        Assert.True(BundledModInstaller.HasAnyInstalledMod(dataRoot));
    }

    [Fact]
    public void DiscoverModsWithDiagnosticsReportsInvalidModManifestWithoutHidingValidMods()
    {
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base"), "jyxr-base", "game");
        var brokenDir = Path.Combine(dataRoot.ModsDirectoryPath, "broken-mod");
        Directory.CreateDirectory(brokenDir);
        File.WriteAllText(Path.Combine(brokenDir, "mod.json"), "{ \"id\": \"broken-mod\" }");
        Directory.CreateDirectory(Path.Combine(dataRoot.ModsDirectoryPath, "unrelated-folder"));
        Directory.CreateDirectory(Path.Combine(dataRoot.ModsDirectoryPath, ".installing-temp"));

        var discovery = new ModRegistry(dataRoot).DiscoverModsWithDiagnostics();

        var loaded = Assert.Single(discovery.Mods);
        Assert.Equal("jyxr-base", loaded.ModId);
        var failure = Assert.Single(discovery.Failures);
        Assert.Equal(brokenDir, failure.ModDirectoryPath);
        Assert.Contains("Required mod manifest field", failure.Reason);
    }

    [Fact]
    public void InstallsNewlyBundledAddonOnUpgradeOnceAndRespectsManualDeletion()
    {
        var bundledRoot = Path.Combine(_root, "bundled_mods");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "documents"));
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-base"), "jyxr-base", "game");
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-wanqian"), "jyxr-wanqian", "addon", ["jyxr-base"]);
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base"), "jyxr-base", "game");

        var firstUpgrade = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);
        Assert.Equal(BundledModInstallStatus.Installed, firstUpgrade.Status);
        Assert.Equal(["jyxr-wanqian"], firstUpgrade.InstalledModIds);
        Assert.True(Directory.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian")));

        // User deletes the bundled addon later; subsequent launches must not force-reinstall it.
        Directory.Delete(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), recursive: true);
        var afterDeletion = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);
        Assert.Equal(BundledModInstallStatus.AlreadyInitialized, afterDeletion.Status);
        Assert.Empty(afterDeletion.InstalledModIds);
        Assert.False(Directory.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian")));
    }

    [Fact]
    public void InitializesAndUpgradesBundledModsFromArchiveWhileRespectingManualDeletion()
    {
        var staging = Path.Combine(_root, "archive-src");
        CreateValidMod(Path.Combine(staging, "jyxr-base"), "jyxr-base", "game");
        CreateValidMod(Path.Combine(staging, "jyxr-wanqian"), "jyxr-wanqian", "game");
        CreateValidMod(Path.Combine(staging, "addon-a"), "addon-a", "addon", ["jyxr-base"]);
        var zipPath = Path.Combine(_root, "bundled-mods.zip");
        ZipFile.CreateFromDirectory(staging, zipPath);

        // Scenario 1: Existing official base user gets newly bundled Wanqian + addon without overwriting base.
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "android-existing"));
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base"), "jyxr-base", "game");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt"), "keep-me");

        Assert.True(BundledModInstaller.NeedsArchiveInitialization(["jyxr-base", "jyxr-wanqian", "addon-a"], dataRoot));
        using (var fs = File.OpenRead(zipPath))
        {
            var result = BundledModInstaller.EnsureInitializedFromArchive(fs, dataRoot);
            Assert.Equal(BundledModInstallStatus.Installed, result.Status);
            Assert.Contains("jyxr-wanqian", result.InstalledModIds);
            Assert.Contains("addon-a", result.InstalledModIds);
            Assert.DoesNotContain("jyxr-base", result.InstalledModIds);
        }

        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt")));
        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "mod.json")));
        Assert.False(BundledModInstaller.NeedsArchiveInitialization(["jyxr-base", "jyxr-wanqian", "addon-a"], dataRoot));

        // Scenario 2: Manual deletion is respected on subsequent launches.
        Directory.Delete(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), recursive: true);
        Assert.False(BundledModInstaller.NeedsArchiveInitialization(["jyxr-base", "jyxr-wanqian", "addon-a"], dataRoot));
        using (var fs = File.OpenRead(zipPath))
        {
            var second = BundledModInstaller.EnsureInitializedFromArchive(fs, dataRoot);
            Assert.Equal(BundledModInstallStatus.AlreadyInitialized, second.Status);
            Assert.Empty(second.InstalledModIds);
        }
    }

    [Fact]
    public void CompareModVersion_HandlesMultiDigitNumericSegmentsAndPrereleases()
    {
        Assert.True(BundledModInstaller.CompareModVersion("3.96.10", "3.96.9") > 0);
        Assert.True(BundledModInstaller.CompareModVersion("3.96.11", "3.96.10") > 0);
        Assert.True(BundledModInstaller.CompareModVersion("3.96.11", "3.96.11") == 0);
        Assert.True(BundledModInstaller.CompareModVersion("3.96.10", "3.96.11") < 0);
        Assert.True(BundledModInstaller.CompareModVersion("3.96.11", "3.96.11-beta1") > 0);
        Assert.True(BundledModInstaller.CompareModVersion("v3.96.11", "3.96.10") > 0);
    }

    [Fact]
    public void UpgradesExistingBundledModFromDirectoryWhenVersionIncreasesAndPreventsDowngrade()
    {
        var bundledRoot = Path.Combine(_root, "bundled_upgrade");
        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "ios-upgrade"));

        // Existing user has base 1.1.0 (unchanged) + wanqian 3.96.9 (stale data)
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base"), "jyxr-base", "game", version: "1.1.0");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt"), "keep-base");
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.9");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt"), "old-3.96.9");

        // New client ships base 1.1.0 + wanqian 3.96.11
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-base"), "jyxr-base", "game", version: "1.1.0");
        CreateValidMod(Path.Combine(bundledRoot, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.11");
        File.WriteAllText(Path.Combine(bundledRoot, "jyxr-wanqian", "data", "marker.txt"), "new-3.96.11");

        Assert.True(BundledModInstaller.HasPendingBundledMods(bundledRoot, dataRoot));
        var upgrade = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);

        Assert.Equal(BundledModInstallStatus.Installed, upgrade.Status);
        Assert.Empty(upgrade.InstalledModIds);
        Assert.Equal(["jyxr-wanqian"], upgrade.UpgradedModIds);
        Assert.Equal("new-3.96.11", File.ReadAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt")));
        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt")));
        Assert.False(BundledModInstaller.HasPendingBundledMods(bundledRoot, dataRoot));

        // Same version: no further overwrite
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "user-tweak.txt"), "keep-me");
        var second = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);
        Assert.Equal(BundledModInstallStatus.AlreadyInitialized, second.Status);
        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "user-tweak.txt")));

        // User manually imports a newer version (3.96.12): bundled 3.96.11 must NEVER downgrade it!
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.12");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt"), "newer-3.96.12");
        Assert.False(BundledModInstaller.HasPendingBundledMods(bundledRoot, dataRoot));
        var downgradeAttempt = BundledModInstaller.EnsureInitialized(bundledRoot, dataRoot);
        Assert.Equal(BundledModInstallStatus.AlreadyInitialized, downgradeAttempt.Status);
        Assert.Equal("newer-3.96.12", File.ReadAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt")));
    }

    [Fact]
    public void UpgradesExistingBundledModFromArchiveUsingVersionedManifestAndPreventsDowngrade()
    {
        var staging = Path.Combine(_root, "archive-upgrade-src");
        CreateValidMod(Path.Combine(staging, "jyxr-base"), "jyxr-base", "game", version: "1.1.0");
        CreateValidMod(Path.Combine(staging, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.11");
        File.WriteAllText(Path.Combine(staging, "jyxr-wanqian", "data", "marker.txt"), "archive-3.96.11");
        var zipPath = Path.Combine(_root, "bundled-mods-v39611.zip");
        ZipFile.CreateFromDirectory(staging, zipPath);

        var dataRoot = ProjectDataRoot.FromPath(Path.Combine(_root, "android-upgrade"));
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base"), "jyxr-base", "game", version: "1.1.0");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt"), "keep-base");
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.10");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt"), "stale-3.96.10");

        string[] manifestEntries = ["jyxr-base=1.1.0", "jyxr-wanqian=3.96.11"];
        Assert.True(BundledModInstaller.NeedsArchiveInitialization(manifestEntries, dataRoot));

        using (var fs = File.OpenRead(zipPath))
        {
            var result = BundledModInstaller.EnsureInitializedFromArchive(fs, dataRoot);
            Assert.Equal(BundledModInstallStatus.Installed, result.Status);
            Assert.Empty(result.InstalledModIds);
            Assert.Equal(["jyxr-wanqian"], result.UpgradedModIds);
        }

        Assert.Equal("archive-3.96.11", File.ReadAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt")));
        Assert.True(File.Exists(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-base", "user-note.txt")));
        Assert.False(BundledModInstaller.NeedsArchiveInitialization(manifestEntries, dataRoot));

        // Higher user-installed version (3.96.12) must never be downgraded by archive 3.96.11
        CreateValidMod(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian"), "jyxr-wanqian", "game", version: "3.96.12");
        File.WriteAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt"), "user-3.96.12");
        Assert.False(BundledModInstaller.NeedsArchiveInitialization(manifestEntries, dataRoot));
        using (var fs = File.OpenRead(zipPath))
        {
            var noDowngrade = BundledModInstaller.EnsureInitializedFromArchive(fs, dataRoot);
            Assert.Equal(BundledModInstallStatus.AlreadyInitialized, noDowngrade.Status);
            Assert.Empty(noDowngrade.UpgradedModIds);
        }
        Assert.Equal("user-3.96.12", File.ReadAllText(Path.Combine(dataRoot.ModsDirectoryPath, "jyxr-wanqian", "data", "marker.txt")));
    }

    private static void CreateValidMod(
        string modDirectory,
        string modId,
        string modType,
        IReadOnlyList<string>? dependencies = null,
        string version = "1.0.0")
    {
        Directory.CreateDirectory(Path.Combine(modDirectory, "data"));
        var saveImpact = string.Equals(modType, "game", StringComparison.Ordinal) ? "structural" : "gameplay";
        var depsJson = dependencies is null || dependencies.Count == 0
            ? "[]"
            : "[" + string.Join(", ", dependencies.Select(static d => $"\"{d}\"")) + "]";
        File.WriteAllText(
            Path.Combine(modDirectory, "mod.json"),
            $$"""
            {
              "id": "{{modId}}",
              "name": "{{modId}}",
              "version": "{{version}}",
              "type": "{{modType}}",
              "dependencies": {{depsJson}},
              "saveImpact": "{{saveImpact}}"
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
