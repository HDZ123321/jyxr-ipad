using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Model;

namespace Game.Content.Loading;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(ContentPackage))]
[JsonSerializable(typeof(GameConfig))]
internal partial class GameContentJsonContext : JsonSerializerContext;
