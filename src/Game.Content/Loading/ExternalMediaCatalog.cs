namespace Game.Content.Loading;

public sealed class ExternalMediaCatalog
{
    private sealed record MediaLayer(
        IReadOnlyDictionary<string, string> ExactFiles,
        IReadOnlyDictionary<string, string> CaseInsensitiveFiles);

    private readonly IReadOnlyList<MediaLayer> _layers;

    public ExternalMediaCatalog(IEnumerable<string> modDirectoriesInLoadOrder)
    {
        var directories = new[]
        {
            (Name: "art", Extensions: MediaReferenceResolver.RasterTextureExtensions),
            (Name: "audio", Extensions: MediaReferenceResolver.AudioExtensions),
        };
        var layers = new List<MediaLayer>();
        foreach (var modDirectory in modDirectoriesInLoadOrder)
        {
            var exactFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            var caseInsensitiveFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, extensions) in directories)
            {
                var directory = CaseInsensitivePathResolver.ResolveDirectory(modDirectory, $"assets/{name}");
                if (directory is null || !Directory.Exists(directory))
                {
                    continue;
                }

                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = false,
                };
                foreach (var file in Directory.EnumerateFiles(directory, "*", options)
                             .OrderBy(static path => path, StringComparer.Ordinal))
                {
                    if (extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    {
                        var relativePath = Path.GetRelativePath(directory, file).Replace('\\', '/');
                        var key = $"{name}/{relativePath}";
                        var fullPath = Path.GetFullPath(file);
                        exactFiles.TryAdd(key, fullPath);
                        caseInsensitiveFiles.TryAdd(key, fullPath);
                    }
                }
            }

            layers.Add(new MediaLayer(exactFiles, caseInsensitiveFiles));
        }

        _layers = layers;
    }

    public string? Resolve(IReadOnlyList<string> candidateAssetPaths)
    {
        // Respect mod load priority first: within each mod layer, prefer exact-case matches
        // and fall back to case-insensitive matches for case-sensitive filesystems (iOS APFS / Linux).
        for (var index = _layers.Count - 1; index >= 0; index--)
        {
            var layer = _layers[index];
            foreach (var candidate in candidateAssetPaths)
            {
                if (layer.ExactFiles.TryGetValue(candidate, out var path))
                {
                    return path;
                }
            }

            foreach (var candidate in candidateAssetPaths)
            {
                if (layer.CaseInsensitiveFiles.TryGetValue(candidate, out var path))
                {
                    return path;
                }
            }
        }

        return null;
    }
}
