using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Game.Core.Definitions;
using Game.Core.Serialization;
using Game.Core.Story;

namespace Game.Content.Loading;

public sealed record ModContentInput(
    string ModId,
    string ModDirectoryPath,
    bool Required)
{
    public string DataDirectoryPath => CaseInsensitivePathResolver.ResolveDirectoryOrDefault(ModDirectoryPath, "data");
    public string PatchDirectoryPath => CaseInsensitivePathResolver.ResolveDirectoryOrDefault(ModDirectoryPath, "patches");
}

public sealed partial class JsonContentLoader
{
    internal static JsonSerializerOptions ContentJson { get; } = CreateContentJson();

    public InMemoryContentRepository LoadFromFile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var package = JsonSerializer.Deserialize<ContentPackage>(json, ContentJson)
            ?? throw new InvalidOperationException("Unable to deserialize content package.");
        return LoadFromPackage(package);
    }

    public InMemoryContentRepository LoadFromDirectory(string directoryPath) =>
        LoadFromPackage(LoadPackageFromDirectory(directoryPath), LoadStoryScripts(directoryPath));

    public InMemoryContentRepository LoadFromMods(IReadOnlyList<ModContentInput> inputs)
        => LoadModContent(inputs).Repository;

    public LoadedModContent LoadModContent(IReadOnlyList<ModContentInput> inputs) =>
        ModContentLoader.Load(inputs);

    public InMemoryContentRepository LoadFromPackage(
        ContentPackage package,
        IReadOnlyDictionary<string, StoryScript>? storyScripts = null,
        Game.Core.Model.GameConfig? config = null)
    {
        var repository = BuildRepository(package, storyScripts ?? new Dictionary<string, StoryScript>(StringComparer.Ordinal));
        ValidateRepository(repository, config);
        return repository;
    }

    internal static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static JsonSerializerOptions CreateContentJson() =>
        new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
            TypeInfoResolver = GameJson.WithInitPropertyDefaults(GameContentJsonContext.Default),
        };
}
