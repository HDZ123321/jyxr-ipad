using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Game.Application.Mods;

public enum BundledModInstallStatus
{
    AlreadyInitialized,
    NoBundledMods,
    Installed,
}

public sealed record BundledModInstallResult(
    BundledModInstallStatus Status,
    IReadOnlyList<string> InstalledModIds,
    IReadOnlyList<string> UpgradedModIds)
{
    public BundledModInstallResult(
        BundledModInstallStatus status,
        IReadOnlyList<string> installedModIds)
        : this(status, installedModIds, [])
    {
    }
}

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
        var upgradedModIds = new List<string>(sourceModDirectories.Length);
        var existingModsById = BuildExistingModsById(projectDataRoot);

        if (!hasInstalledGameMod)
        {
            foreach (var sourceModDirectory in sourceModDirectories)
            {
                var folderName = Path.GetFileName(sourceModDirectory);
                var manifest = TryLoadBundledManifest(projectDataRoot, sourceModDirectory);
                if (manifest is not null && existingModsById.TryGetValue(manifest.Id, out var existingMod))
                {
                    if (IsBundledVersionNewer(manifest.Version, existingMod.Manifest.Version))
                    {
                        ReplaceBundledModDirectory(
                            sourceModDirectory,
                            existingMod.ModDirectoryPath,
                            folderName,
                            projectDataRoot,
                            logInfo);
                        upgradedModIds.Add(manifest.Id);
                        initializedHistory.Add(folderName);
                        initializedHistory.Add(manifest.Id);
                    }

                    continue;
                }

                var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
                if (Directory.Exists(targetModDirectory))
                {
                    continue;
                }

                InstallBundledModDirectory(sourceModDirectory, targetModDirectory, folderName, projectDataRoot, logInfo);
                installedModIds.Add(folderName);
                initializedHistory.Add(folderName);
                if (manifest is not null)
                {
                    initializedHistory.Add(manifest.Id);
                }
            }
        }
        else
        {
            var existingModIds = new HashSet<string>(existingModsById.Keys, StringComparer.OrdinalIgnoreCase);

            foreach (var sourceModDirectory in sourceModDirectories)
            {
                var folderName = Path.GetFileName(sourceModDirectory);
                var manifest = TryLoadBundledManifest(projectDataRoot, sourceModDirectory);
                if (manifest is not null && existingModsById.TryGetValue(manifest.Id, out var existingMod))
                {
                    if (IsBundledVersionNewer(manifest.Version, existingMod.Manifest.Version))
                    {
                        ReplaceBundledModDirectory(
                            sourceModDirectory,
                            existingMod.ModDirectoryPath,
                            folderName,
                            projectDataRoot,
                            logInfo);
                        upgradedModIds.Add(manifest.Id);
                        initializedHistory.Add(folderName);
                        initializedHistory.Add(manifest.Id);
                    }

                    continue;
                }

                var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
                if (Directory.Exists(targetModDirectory) || initializedHistory.Contains(folderName))
                {
                    continue;
                }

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

        if (installedModIds.Count > 0 || upgradedModIds.Count > 0)
        {
            SaveInitializedHistory(projectDataRoot, initializedHistory);
            return new BundledModInstallResult(BundledModInstallStatus.Installed, installedModIds, upgradedModIds);
        }

        return new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
    }

    public static bool HasPendingBundledMods(
        string? bundledModsDirectoryPath,
        ProjectDataRoot projectDataRoot)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);
        if (string.IsNullOrWhiteSpace(bundledModsDirectoryPath) || !Directory.Exists(bundledModsDirectoryPath))
        {
            return false;
        }

        var sourceModDirectories = Directory.EnumerateDirectories(bundledModsDirectoryPath)
            .Where(static dir =>
                !Path.GetFileName(dir).StartsWith('.') &&
                ModFilePathResolver.ResolveFile(dir, ModManifest.FileName) is not null)
            .ToArray();

        if (sourceModDirectories.Length == 0)
        {
            return false;
        }

        var existingModsById = BuildExistingModsById(projectDataRoot);
        if (!HasAnyInstalledMod(projectDataRoot))
        {
            foreach (var dir in sourceModDirectories)
            {
                var manifest = TryLoadBundledManifest(projectDataRoot, dir);
                if (manifest is not null &&
                    existingModsById.TryGetValue(manifest.Id, out var existingMod) &&
                    IsBundledVersionNewer(manifest.Version, existingMod.Manifest.Version))
                {
                    return true;
                }

                if (!Directory.Exists(Path.Combine(projectDataRoot.ModsDirectoryPath, Path.GetFileName(dir))))
                {
                    return true;
                }
            }

            return false;
        }

        var initializedHistory = LoadInitializedHistory(projectDataRoot);
        var existingModIds = new HashSet<string>(existingModsById.Keys, StringComparer.OrdinalIgnoreCase);

        foreach (var sourceModDirectory in sourceModDirectories)
        {
            var folderName = Path.GetFileName(sourceModDirectory);
            var manifest = TryLoadBundledManifest(projectDataRoot, sourceModDirectory);
            if (manifest is not null && existingModsById.TryGetValue(manifest.Id, out var existingMod))
            {
                if (IsBundledVersionNewer(manifest.Version, existingMod.Manifest.Version))
                {
                    return true;
                }

                continue;
            }

            var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
            if (Directory.Exists(targetModDirectory) || initializedHistory.Contains(folderName))
            {
                continue;
            }

            if (manifest is null ||
                manifest.Type != ModType.Addon ||
                existingModIds.Contains(manifest.Id) ||
                initializedHistory.Contains(manifest.Id))
            {
                continue;
            }

            if (manifest.ResolvedDependencies.All(dep => existingModIds.Contains(dep)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool NeedsArchiveInitialization(
        IEnumerable<string> bundledModEntries,
        ProjectDataRoot projectDataRoot)
    {
        ArgumentNullException.ThrowIfNull(bundledModEntries);
        ArgumentNullException.ThrowIfNull(projectDataRoot);

        var parsedEntries = new List<(string Id, string? Version)>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawEntry in bundledModEntries)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                continue;
            }

            var trimmed = rawEntry.Trim();
            var eqIdx = trimmed.IndexOf('=');
            var id = eqIdx >= 0 ? trimmed[..eqIdx].Trim() : trimmed;
            var version = eqIdx >= 0 ? trimmed[(eqIdx + 1)..].Trim() : null;
            if (id.Length == 0 || !seenIds.Add(id))
            {
                continue;
            }

            parsedEntries.Add((id, string.IsNullOrWhiteSpace(version) ? null : version));
        }

        if (parsedEntries.Count == 0)
        {
            return false;
        }

        if (!HasAnyInstalledMod(projectDataRoot))
        {
            return true;
        }

        var initializedHistory = LoadInitializedHistory(projectDataRoot);
        var existingModsById = BuildExistingModsById(projectDataRoot);

        foreach (var (id, bundledVersion) in parsedEntries)
        {
            if (existingModsById.TryGetValue(id, out var existingMod))
            {
                if (!string.IsNullOrWhiteSpace(bundledVersion) &&
                    IsBundledVersionNewer(bundledVersion, existingMod.Manifest.Version))
                {
                    return true;
                }

                continue;
            }

            if (initializedHistory.Contains(id))
            {
                continue;
            }

            if (!Directory.Exists(Path.Combine(projectDataRoot.ModsDirectoryPath, id)))
            {
                return true;
            }
        }

        return false;
    }

    public static BundledModInstallResult EnsureInitializedFromArchive(
        Stream archiveStream,
        ProjectDataRoot projectDataRoot,
        Action<string>? logInfo = null)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        ArgumentNullException.ThrowIfNull(projectDataRoot);

        Directory.CreateDirectory(projectDataRoot.ModsDirectoryPath);
        var hasInstalledGameMod = HasAnyInstalledMod(projectDataRoot);
        var initializedHistory = LoadInitializedHistory(projectDataRoot);
        var existingModsById = BuildExistingModsById(projectDataRoot);
        var existingModIds = new HashSet<string>(existingModsById.Keys, StringComparer.OrdinalIgnoreCase);

        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);

        // Discover top-level MOD folders inside the archive by locating <folder>/mod.json entries
        // and read their lightweight manifest headers (id & version) without extracting unchanged mods.
        var candidateManifestEntries = new SortedDictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var normalized = entry.FullName.Replace('\\', '/');
            var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 &&
                !parts[0].StartsWith('.') &&
                string.Equals(parts[1], ModManifest.FileName, StringComparison.OrdinalIgnoreCase))
            {
                candidateManifestEntries.TryAdd(parts[0], entry);
            }
        }

        if (candidateManifestEntries.Count == 0)
        {
            return hasInstalledGameMod
                ? new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, [])
                : new BundledModInstallResult(BundledModInstallStatus.NoBundledMods, []);
        }

        var foldersToExtract = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var upgradeTargetsByFolder = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, manifestEntry) in candidateManifestEntries)
        {
            var header = TryReadArchiveManifestHeader(manifestEntry);
            var lookupId = header?.Id ?? folder;

            if (existingModsById.TryGetValue(lookupId, out var existingMod) ||
                existingModsById.TryGetValue(folder, out existingMod))
            {
                if (header is { } h && IsBundledVersionNewer(h.Version, existingMod.Manifest.Version))
                {
                    foldersToExtract.Add(folder);
                    upgradeTargetsByFolder[folder] = existingMod.ModDirectoryPath;
                }

                continue;
            }

            var targetDir = Path.Combine(projectDataRoot.ModsDirectoryPath, folder);
            if (Directory.Exists(targetDir))
            {
                continue;
            }

            if (hasInstalledGameMod &&
                (initializedHistory.Contains(folder) ||
                 (header is { } h2 && initializedHistory.Contains(h2.Id))))
            {
                continue;
            }

            foldersToExtract.Add(folder);
        }

        if (foldersToExtract.Count == 0)
        {
            return new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
        }

        var stagingRoot = Path.Combine(
            projectDataRoot.ModsDirectoryPath,
            $".installing-archive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingRoot);

        try
        {
            foreach (var entry in archive.Entries)
            {
                var normalized = entry.FullName.Replace('\\', '/');
                var parts = normalized.TrimEnd('/').Split('/');
                if (parts.Length == 0 || !foldersToExtract.Contains(parts[0]))
                {
                    continue;
                }

                if (parts.Any(part => part is "" or "." or ".." ||
                                      part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains(':')) ||
                    ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                {
                    throw new InvalidDataException($"内置 MOD 压缩包包含不安全的路径：{entry.FullName}");
                }

                if (parts.Skip(1).Any(part => SkippedDirectoryNames.Contains(part)))
                {
                    continue;
                }

                var fileName = parts[^1];
                if (!normalized.EndsWith('/') && SkippedFileNames.Contains(fileName))
                {
                    continue;
                }

                var targetPath = Path.GetFullPath(Path.Combine(stagingRoot, Path.Combine(parts)));
                if (!targetPath.StartsWith(stagingRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"内置 MOD 压缩包路径超出范围：{entry.FullName}");
                }

                if (normalized.EndsWith('/'))
                {
                    Directory.CreateDirectory(targetPath);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                using var input = entry.Open();
                using var output = new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
                input.CopyTo(output, 81920);
            }

            // Install Game mods before Addons so addon dependency checks succeed in a single pass.
            var stagedMods = foldersToExtract
                .Select(folder => (Folder: folder, Dir: Path.Combine(stagingRoot, folder)))
                .Where(static item => Directory.Exists(item.Dir))
                .Select(item => (item.Folder, item.Dir, Manifest: TryLoadBundledManifest(projectDataRoot, item.Dir)))
                .Where(static item => item.Manifest is not null)
                .OrderBy(static item => item.Manifest!.Type == ModType.Game ? 0 : 1)
                .ThenBy(static item => item.Folder, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var installedModIds = new List<string>(stagedMods.Length);
            var upgradedModIds = new List<string>(stagedMods.Length);
            foreach (var (folder, stagedDir, manifest) in stagedMods)
            {
                if (manifest is null)
                {
                    continue;
                }

                if (upgradeTargetsByFolder.TryGetValue(folder, out var upgradeTargetDir))
                {
                    if (existingModsById.TryGetValue(manifest.Id, out var currentInstalled) &&
                        !IsBundledVersionNewer(manifest.Version, currentInstalled.Manifest.Version))
                    {
                        continue;
                    }

                    AtomicReplaceDirectory(stagedDir, upgradeTargetDir, projectDataRoot.ModsDirectoryPath, folder);
                    upgradedModIds.Add(manifest.Id);
                    existingModIds.Add(manifest.Id);
                    initializedHistory.Add(folder);
                    initializedHistory.Add(manifest.Id);
                    logInfo?.Invoke($"Upgraded bundled archive mod '{manifest.Id}' to v{manifest.Version} at '{upgradeTargetDir}'.");
                    continue;
                }

                var targetDir = Path.Combine(projectDataRoot.ModsDirectoryPath, folder);
                if (Directory.Exists(targetDir) || existingModIds.Contains(manifest.Id))
                {
                    continue;
                }

                if (hasInstalledGameMod && initializedHistory.Contains(manifest.Id))
                {
                    continue;
                }

                if (manifest.Type == ModType.Addon &&
                    !manifest.ResolvedDependencies.All(dep => existingModIds.Contains(dep)))
                {
                    continue;
                }

                Directory.Move(stagedDir, targetDir);
                installedModIds.Add(folder);
                existingModIds.Add(manifest.Id);
                initializedHistory.Add(folder);
                initializedHistory.Add(manifest.Id);
                logInfo?.Invoke($"Initialized bundled archive mod '{folder}' to '{targetDir}'.");
            }

            if (installedModIds.Count > 0 || upgradedModIds.Count > 0)
            {
                SaveInitializedHistory(projectDataRoot, initializedHistory);
                return new BundledModInstallResult(BundledModInstallStatus.Installed, installedModIds, upgradedModIds);
            }

            return new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
        }
        finally
        {
            TryDeleteDirectory(stagingRoot);
        }
    }

    public static int CompareModVersion(string? leftVersion, string? rightVersion)
    {
        var (leftParts, leftPre) = ParseModVersion(leftVersion);
        var (rightParts, rightPre) = ParseModVersion(rightVersion);

        var maxLen = Math.Max(leftParts.Length, rightParts.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var l = i < leftParts.Length ? leftParts[i] : 0;
            var r = i < rightParts.Length ? rightParts[i] : 0;
            if (l != r)
            {
                return l.CompareTo(r);
            }
        }

        if (leftParts.Length == 0 && rightParts.Length == 0)
        {
            return StringComparer.OrdinalIgnoreCase.Compare(leftVersion?.Trim() ?? string.Empty, rightVersion?.Trim() ?? string.Empty);
        }

        // Release version (no prerelease tag) is newer than a prerelease with the same numeric parts.
        var leftHasPre = !string.IsNullOrEmpty(leftPre);
        var rightHasPre = !string.IsNullOrEmpty(rightPre);
        if (leftHasPre != rightHasPre)
        {
            return leftHasPre ? -1 : 1;
        }

        return StringComparer.OrdinalIgnoreCase.Compare(leftPre, rightPre);
    }

    private static bool IsBundledVersionNewer(string? bundledVersion, string? installedVersion) =>
        !string.IsNullOrWhiteSpace(bundledVersion) &&
        !string.IsNullOrWhiteSpace(installedVersion) &&
        CompareModVersion(bundledVersion, installedVersion) > 0;

    private static (int[] NumericParts, string Prerelease) ParseModVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ([], string.Empty);
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var dashIdx = trimmed.IndexOf('-');
        var core = dashIdx >= 0 ? trimmed[..dashIdx] : trimmed;
        var prerelease = dashIdx >= 0 ? trimmed[(dashIdx + 1)..].Trim() : string.Empty;

        var segments = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var parts = new List<int>(segments.Length);
        foreach (var seg in segments)
        {
            if (int.TryParse(seg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
            {
                parts.Add(num);
            }
            else
            {
                // Extract leading numeric prefix if mixed (e.g., "10a" -> 10) and keep rest in prerelease
                var digits = new string(seg.Trim().TakeWhile(char.IsDigit).ToArray());
                if (digits.Length > 0 && int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prefixNum))
                {
                    parts.Add(prefixNum);
                    var tail = seg.Trim()[digits.Length..];
                    prerelease = string.IsNullOrEmpty(prerelease) ? tail : $"{tail}-{prerelease}";
                }
                else
                {
                    return ([], trimmed);
                }
            }
        }

        return (parts.ToArray(), prerelease);
    }

    private static Dictionary<string, ModContext> BuildExistingModsById(ProjectDataRoot projectDataRoot)
    {
        var map = new Dictionary<string, ModContext>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(projectDataRoot.ModsDirectoryPath))
        {
            return map;
        }

        foreach (var mod in new ModRegistry(projectDataRoot).DiscoverMods())
        {
            map.TryAdd(mod.ModId, mod);
        }

        return map;
    }

    private static (string Id, string Version)? TryReadArchiveManifestHeader(ZipArchiveEntry manifestEntry)
    {
        try
        {
            using var stream = manifestEntry.Open();
            using var doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? id = null;
            string? version = null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                if (string.Equals(prop.Name, "id", StringComparison.OrdinalIgnoreCase))
                {
                    id = prop.Value.GetString()?.Trim();
                }
                else if (string.Equals(prop.Name, "version", StringComparison.OrdinalIgnoreCase))
                {
                    version = prop.Value.GetString()?.Trim();
                }
            }

            return !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(version)
                ? (id, version)
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static void ReplaceBundledModDirectory(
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
            AtomicReplaceDirectory(stagingDirectory, targetModDirectory, projectDataRoot.ModsDirectoryPath, folderName);
            logInfo?.Invoke($"Upgraded bundled mod '{folderName}' at '{targetModDirectory}'.");
        }
        catch
        {
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
    }

    private static void AtomicReplaceDirectory(
        string stagedNewDirectory,
        string targetDirectory,
        string modsRootPath,
        string folderName)
    {
        if (!Directory.Exists(targetDirectory))
        {
            Directory.Move(stagedNewDirectory, targetDirectory);
            return;
        }

        var backupDirectory = Path.Combine(modsRootPath, $".replacing-{folderName}-{Guid.NewGuid():N}");
        Directory.Move(targetDirectory, backupDirectory);
        try
        {
            Directory.Move(stagedNewDirectory, targetDirectory);
        }
        catch
        {
            // Roll back to previous working mod directory if moving staged files into place fails.
            if (!Directory.Exists(targetDirectory) && Directory.Exists(backupDirectory))
            {
                try
                {
                    Directory.Move(backupDirectory, targetDirectory);
                }
                catch
                {
                    // Best-effort rollback; original exception will propagate.
                }
            }

            throw;
        }

        TryDeleteDirectory(backupDirectory);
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
