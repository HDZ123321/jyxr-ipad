using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Game.Application.Mods;
using Game.Core.Persistence;
using Game.Core.Serialization;

namespace Game.Godot.Persistence;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(LocalSaveEnvelope))]
[JsonSerializable(typeof(UserSettingsRecord))]
[JsonSerializable(typeof(GameProfileRecord))]
internal partial class GameGodotJsonContext : JsonSerializerContext;

internal static class GameGodotJson
{
	public static JsonSerializerOptions Default { get; } = GameJson.CreateOptions(
		JsonTypeInfoResolver.Combine(
			GameGodotJsonContext.Default,
			GameApplicationJsonContext.Default,
			GameCoreJsonContext.Default));
}
