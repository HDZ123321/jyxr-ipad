namespace Game.Application.Mods;

public enum BundledModInstallStatus
{
    AlreadyInitialized,
    NoBundledMods,
    Installed,
}

public sealed record BundledModInstallResult(
    BundledModInstallStatus Status,
    IReadOnlyList<string> InstalledModIds);

public sealed record BundledModsProbeResult(
    string? ResolvedPath,
    IReadOnlyList<string> ProbedPaths,
    string? DiagnosticError = null);

public static class BundledModInstaller
{
    public const string BundledModsFolderName = "bundled_mods";
    private const string InitializedHistoryFileName = "bundled-initialized.txt";
    private static readonly HashSet<string> SkippedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store",
        ".gdignore",
        ".nomedia",
        ".git",
        ".gitignore",
        "Thumbs.db",
    };

    private static readonly HashSet<string> SkippedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        "__MACOSX",
    };

    public static BundledModsProbeResult ProbeBundledModsDirectory(
        ProjectDataRoot projectDataRoot,
        IEnumerable<string?> candidateBaseDirectories,
        IEnumerable<string?>? siblingModBaseDirectories = null,
        IEnumerable<string?>? directCandidatePaths = null,
        string? diagnosticError = null)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);
        ArgumentNullException.ThrowIfNull(candidateBaseDirectories);

        var probedPaths = new List<string>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedUserModsPath = NormalizeFullPath(projectDataRoot.ModsDirectoryPath);

        foreach (var baseDirectory in candidateBaseDirectories)
        {
            var normalizedBase = TryNormalizeRootedDirectory(baseDirectory);
            if (normalizedBase is null)
            {
                continue;
            }

            var candidate = NormalizeFullPath(Path.Combine(normalizedBase, BundledModsFolderName));
            if (seenPaths.Add(candidate))
            {
                probedPaths.Add(candidate);
                if (Directory.Exists(candidate))
                {
                    return new BundledModsProbeResult(candidate, probedPaths);
                }
            }
        }

        if (directCandidatePaths is not null)
        {
            foreach (var directCandidate in directCandidatePaths)
            {
                var normalizedCandidate = TryNormalizeRootedDirectory(directCandidate);
                if (normalizedCandidate is null)
                {
                    continue;
                }

                if (seenPaths.Add(normalizedCandidate))
                {
                    probedPaths.Add(normalizedCandidate);
                    if (Directory.Exists(normalizedCandidate))
                    {
                        return new BundledModsProbeResult(normalizedCandidate, probedPaths);
                    }
                }
            }
        }

        if (siblingModBaseDirectories is not null)
        {
            foreach (var baseDirectory in siblingModBaseDirectories)
            {
                var normalizedBase = TryNormalizeRootedDirectory(baseDirectory);
                if (normalizedBase is null)
                {
                    continue;
                }

                var siblingMods = NormalizeFullPath(Path.Combine(normalizedBase, "mods"));
                if (string.Equals(siblingMods, normalizedUserModsPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seenPaths.Add(siblingMods))
                {
                    probedPaths.Add(siblingMods);
                    if (Directory.Exists(siblingMods))
                    {
                        return new BundledModsProbeResult(siblingMods, probedPaths);
                    }
                }
            }
        }

        return new BundledModsProbeResult(null, probedPaths, diagnosticError);
    }

    public static bool HasAnyInstalledMod(ProjectDataRoot projectDataRoot)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);
        if (!Directory.Exists(projectDataRoot.ModsDirectoryPath))
        {
            return false;
        }

        return new ModRegistry(projectDataRoot)
            .DiscoverMods()
            .Any(static mod => mod.Manifest.Type == ModType.Game);
    }

    public static BundledModInstallResult EnsureInitialized(
        string? bundledModsDirectoryPath,
        ProjectDataRoot projectDataRoot,
        Action<string>? logInfo = null)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);

        Directory.CreateDirectory(projectDataRoot.ModsDirectoryPath);
        var hasInstalledGameMod = HasAnyInstalledMod(projectDataRoot);

        if (string.IsNullOrWhiteSpace(bundledModsDirectoryPath) || !Directory.Exists(bundledModsDirectoryPath))
        {
            return hasInstalledGameMod
                ? new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, [])
                : new BundledModInstallResult(BundledModInstallStatus.NoBundledMods, []);
        }

        var sourceModDirectories = Directory.EnumerateDirectories(bundledModsDirectoryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .Where(static dir =>
                !Path.GetFileName(dir).StartsWith('.') &&
                ModFilePathResolver.ResolveFile(dir, ModManifest.FileName) is not null)
            .ToArray();

        if (sourceModDirectories.Length == 0)
        {
            return hasInstalledGameMod
                ? new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, [])
                : new BundledModInstallResult(BundledModInstallStatus.NoBundledMods, []);
        }

        var initializedHistory = LoadInitializedHistory(projectDataRoot);
        var installedModIds = new List<string>(sourceModDirectories.Length);

        if (!hasInstalledGameMod)
        {
            foreach (var sourceModDirectory in sourceModDirectories)
            {
                var folderName = Path.GetFileName(sourceModDirectory);
                var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
                if (Directory.Exists(targetModDirectory))
                {
                    continue;
                }

                InstallBundledModDirectory(sourceModDirectory, targetModDirectory, folderName, projectDataRoot, logInfo);
                installedModIds.Add(folderName);
                initializedHistory.Add(folderName);
                if (TryLoadBundledManifest(projectDataRoot, sourceModDirectory) is { } manifest)
                {
                    initializedHistory.Add(manifest.Id);
                }
            }
        }
        else
        {
            var existingModIds = new HashSet<string>(
                new ModRegistry(projectDataRoot).DiscoverMods().Select(static mod => mod.ModId),
                StringComparer.OrdinalIgnoreCase);

            foreach (var sourceModDirectory in sourceModDirectories)
            {
                var folderName = Path.GetFileName(sourceModDirectory);
                var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
                if (Directory.Exists(targetModDirectory) || initializedHistory.Contains(folderName))
                {
                    continue;
                }

                var manifest = TryLoadBundledManifest(projectDataRoot, sourceModDirectory);
                if (manifest is null ||
                    manifest.Type != ModType.Addon ||
                    existingModIds.Contains(manifest.Id) ||
                    initializedHistory.Contains(manifest.Id))
                {
                    continue;
                }

                if (!manifest.ResolvedDependencies.All(dep => existingModIds.Contains(dep)))
                {
                    continue;
                }

                InstallBundledModDirectory(sourceModDirectory, targetModDirectory, folderName, projectDataRoot, logInfo);
                installedModIds.Add(folderName);
                existingModIds.Add(manifest.Id);
                initializedHistory.Add(folderName);
                initializedHistory.Add(manifest.Id);
            }
        }

        if (installedModIds.Count > 0)
        {
            SaveInitializedHistory(projectDataRoot, initializedHistory);
            return new BundledModInstallResult(BundledModInstallStatus.Installed, installedModIds);
        }

        return new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
    }

    private static void InstallBundledModDirectory(
        string sourceModDirectory,
        string targetModDirectory,
        string folderName,
        ProjectDataRoot projectDataRoot,
        Action<string>? logInfo)
    {
        var stagingDirectory = Path.Combine(
            projectDataRoot.ModsDirectoryPath,
            $".installing-{folderName}-{Guid.NewGuid():N}");

        try
        {
            CopyDirectoryRecursive(sourceModDirectory, stagingDirectory);
            Directory.Move(stagingDirectory, targetModDirectory);
            logInfo?.Invoke($"Initialized bundled mod '{folderName}' to '{targetModDirectory}'.");
        }
        catch
        {
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
    }

    private static ModManifest? TryLoadBundledManifest(ProjectDataRoot projectDataRoot, string sourceModDirectory)
    {
        try
        {
            return ModRegistry.LoadMod(projectDataRoot, sourceModDirectory).Manifest;
        }
        catch
        {
            return null;
        }
    }

    private static HashSet<string> LoadInitializedHistory(ProjectDataRoot projectDataRoot)
    {
        var history = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(projectDataRoot.LauncherDirectoryPath, InitializedHistoryFileName);
        if (!File.Exists(path))
        {
            return history;
        }

        try
        {
            foreach (var line in File.ReadAllLines(path))
            {
                var trimmed = line.Trim();
                if (trimmed.Length > 0)
                {
                    history.Add(trimmed);
                }
            }
        }
        catch
        {
            // Treat unreadable history as empty; existing mod directories still guard against overwrites.
        }

        return history;
    }

    private static void SaveInitializedHistory(ProjectDataRoot projectDataRoot, HashSet<string> history)
    {
        try
        {
            Directory.CreateDirectory(projectDataRoot.LauncherDirectoryPath);
            var path = Path.Combine(projectDataRoot.LauncherDirectoryPath, InitializedHistoryFileName);
            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllLines(tempPath, history.OrderBy(static id => id, StringComparer.OrdinalIgnoreCase));
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            // Best-effort marker persistence; installed mod directories remain intact.
        }
    }

    private static void CopyDirectoryRecursive(string sourceDirectory, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);

        foreach (var filePath in Directory.EnumerateFiles(sourceDirectory))
        {
            var fileName = Path.GetFileName(filePath);
            if (SkippedFileNames.Contains(fileName))
            {
                continue;
            }

            if (IsReparsePoint(filePath))
            {
                continue;
            }

            CopyFileData(filePath, Path.Combine(destinationDirectory, fileName));
        }

        foreach (var subDirectory in Directory.EnumerateDirectories(sourceDirectory))
        {
            var directoryName = Path.GetFileName(subDirectory);
            if (SkippedDirectoryNames.Contains(directoryName))
            {
                continue;
            }

            if (IsReparsePoint(subDirectory))
            {
                continue;
            }

            CopyDirectoryRecursive(subDirectory, Path.Combine(destinationDirectory, directoryName));
        }
    }

    private static void CopyFileData(string sourcePath, string destinationPath)
    {
        // Stream raw file bytes instead of File.Copy so iOS/macOS bundle read-only mode bits
        // and code-signature extended attributes are never propagated into Documents/mods/.
        using var sourceStream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            FileOptions.SequentialScan);
        using var destinationStream = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920);
        sourceStream.CopyTo(destinationStream, bufferSize: 81920);
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string? TryNormalizeRootedDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.Trim();
        if (!Path.IsPathRooted(trimmed))
        {
            return null;
        }

        try
        {
            return NormalizeFullPath(trimmed);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeFullPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(fullPath);
    }

    private static void TryDeleteDirectory(string directoryPath)
    {
        try
        {
            if (Directory.Exists(directoryPath))
            {
                Directory.Delete(directoryPath, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure during rollback.
        }
    }
}
