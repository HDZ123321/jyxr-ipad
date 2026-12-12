using Game.Core.Story;
using Game.StoryDsl;

namespace Game.Content.Loading;

internal sealed record StorySourceEntry(string ScriptId, string FilePath, StoryScript Script);

internal static class StorySourceReader
{
    public static IEnumerable<StorySourceEntry> Read(string dataDirectoryPath)
    {
        var directory = CaseInsensitivePathResolver.ResolveDirectory(dataDirectoryPath, "stories");
        if (directory is null || !Directory.Exists(directory))
        {
            yield break;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        var paths = Directory.EnumerateFiles(directory, "*.story", options)
            .OrderBy(path => Path.GetRelativePath(directory, path).Replace('\\', '/'), StringComparer.Ordinal);
        foreach (var path in paths)
        {
            StoryScript script;
            try
            {
                script = StoryCompiler.Compile(File.ReadAllText(path), path);
            }
            catch (StoryCompilationException exception)
            {
                throw new ContentLoadException(exception.Message, exception);
            }

            var relativePath = Path.GetRelativePath(directory, path).Replace('\\', '/');
            yield return new StorySourceEntry(relativePath[..^".story".Length], path, script);
        }
    }
}
