using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Game.Core.Serialization;

namespace Game.Application.Mods;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ModManifest))]
[JsonSerializable(typeof(LauncherSettingsRecord))]
[JsonSerializable(typeof(ModVersionReference))]
public partial class GameApplicationJsonContext : JsonSerializerContext;

public static class GameApplicationJson
{
    public static JsonSerializerOptions Default { get; } = GameJson.CreateOptions(
        JsonTypeInfoResolver.Combine(
            GameApplicationJsonContext.Default,
            GameCoreJsonContext.Default));
}
