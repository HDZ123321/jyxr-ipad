namespace Game.Content.Loading;

internal static class CaseInsensitivePathResolver
{
    public static string? ResolveFile(string baseDirectory, string relativePath) =>
        ResolvePath(baseDirectory, relativePath, expectDirectory: false);

    public static string? ResolveDirectory(string baseDirectory, string relativePath) =>
        ResolvePath(baseDirectory, relativePath, expectDirectory: true);

    public static string ResolveFileOrDefault(string baseDirectory, string relativePath) =>
        ResolveFile(baseDirectory, relativePath)
        ?? Path.Combine(baseDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));

    public static string ResolveDirectoryOrDefault(string baseDirectory, string relativePath) =>
        ResolveDirectory(baseDirectory, relativePath)
        ?? Path.Combine(baseDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static string? ResolvePath(string baseDirectory, string relativePath, bool expectDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || string.IsNullOrWhiteSpace(relativePath))
        {
            return null;
        }

        var normalized = relativePath.Trim().Replace('\\', '/').Trim('/');
        if (normalized.Length == 0)
        {
            return expectDirectory && Directory.Exists(baseDirectory) ? baseDirectory : null;
        }

        var exactPath = Path.Combine(baseDirectory, normalized.Replace('/', Path.DirectorySeparatorChar));
        if (expectDirectory ? Directory.Exists(exactPath) : File.Exists(exactPath))
        {
            return exactPath;
        }

        if (!Directory.Exists(baseDirectory))
        {
            return null;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = baseDirectory;
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            var isLast = index == segments.Length - 1;
            var candidate = Path.Combine(current, segment);

            if (!isLast || expectDirectory)
            {
                if (Directory.Exists(candidate))
                {
                    current = candidate;
                    continue;
                }

                var matchedDirectory = FindEntryCaseInsensitive(current, segment, isDirectory: true);
                if (matchedDirectory is null)
                {
                    return null;
                }

                current = matchedDirectory;
            }
            else
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                return FindEntryCaseInsensitive(current, segment, isDirectory: false);
            }
        }

        return current;
    }

    private static string? FindEntryCaseInsensitive(string directory, string targetName, bool isDirectory)
    {
        try
        {
            var entries = isDirectory
                ? Directory.EnumerateDirectories(directory)
                : Directory.EnumerateFiles(directory);
            string? match = null;
            foreach (var entry in entries)
            {
                var name = Path.GetFileName(entry);
                if (!string.Equals(name, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (match is null || string.CompareOrdinal(name, Path.GetFileName(match)) < 0)
                {
                    match = entry;
                }
            }

            return match;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
