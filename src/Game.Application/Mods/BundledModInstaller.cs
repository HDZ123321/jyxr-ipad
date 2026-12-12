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

public static class BundledModInstaller
{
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

    public static bool HasAnyInstalledMod(ProjectDataRoot projectDataRoot)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);
        if (!Directory.Exists(projectDataRoot.ModsDirectoryPath))
        {
            return false;
        }

        foreach (var directory in Directory.EnumerateDirectories(projectDataRoot.ModsDirectoryPath))
        {
            var folderName = Path.GetFileName(directory);
            if (folderName.StartsWith('.'))
            {
                continue;
            }

            if (ModFilePathResolver.ResolveFile(directory, ModManifest.FileName) is not null)
            {
                return true;
            }
        }

        return false;
    }

    public static BundledModInstallResult EnsureInitialized(
        string? bundledModsDirectoryPath,
        ProjectDataRoot projectDataRoot,
        Action<string>? logInfo = null)
    {
        ArgumentNullException.ThrowIfNull(projectDataRoot);

        Directory.CreateDirectory(projectDataRoot.ModsDirectoryPath);
        if (HasAnyInstalledMod(projectDataRoot))
        {
            return new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
        }

        if (string.IsNullOrWhiteSpace(bundledModsDirectoryPath) || !Directory.Exists(bundledModsDirectoryPath))
        {
            return new BundledModInstallResult(BundledModInstallStatus.NoBundledMods, []);
        }

        var sourceModDirectories = Directory.EnumerateDirectories(bundledModsDirectoryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .Where(static dir =>
                !Path.GetFileName(dir).StartsWith('.') &&
                ModFilePathResolver.ResolveFile(dir, ModManifest.FileName) is not null)
            .ToArray();

        if (sourceModDirectories.Length == 0)
        {
            return new BundledModInstallResult(BundledModInstallStatus.NoBundledMods, []);
        }

        var installedModIds = new List<string>(sourceModDirectories.Length);
        foreach (var sourceModDirectory in sourceModDirectories)
        {
            var folderName = Path.GetFileName(sourceModDirectory);
            var targetModDirectory = Path.Combine(projectDataRoot.ModsDirectoryPath, folderName);
            if (Directory.Exists(targetModDirectory))
            {
                continue;
            }

            var stagingDirectory = Path.Combine(
                projectDataRoot.ModsDirectoryPath,
                $".installing-{folderName}-{Guid.NewGuid():N}");

            try
            {
                CopyDirectoryRecursive(sourceModDirectory, stagingDirectory);
                Directory.Move(stagingDirectory, targetModDirectory);
                installedModIds.Add(folderName);
                logInfo?.Invoke($"Initialized bundled mod '{folderName}' to '{targetModDirectory}'.");
            }
            catch
            {
                TryDeleteDirectory(stagingDirectory);
                throw;
            }
        }

        return installedModIds.Count > 0
            ? new BundledModInstallResult(BundledModInstallStatus.Installed, installedModIds)
            : new BundledModInstallResult(BundledModInstallStatus.AlreadyInitialized, []);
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

            if ((File.GetAttributes(filePath) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            File.Copy(filePath, Path.Combine(destinationDirectory, fileName), overwrite: false);
        }

        foreach (var subDirectory in Directory.EnumerateDirectories(sourceDirectory))
        {
            var directoryName = Path.GetFileName(subDirectory);
            if (SkippedDirectoryNames.Contains(directoryName))
            {
                continue;
            }

            if ((File.GetAttributes(subDirectory) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            CopyDirectoryRecursive(subDirectory, Path.Combine(destinationDirectory, directoryName));
        }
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
