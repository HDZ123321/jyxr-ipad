using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Unicode;

namespace Game.Core.Serialization;

public static class GameJson
{
    public static JsonSerializerOptions Default { get; } = CreateOptions(GameCoreJsonContext.Default);

    private static JsonDocumentOptions DocumentOptions { get; } = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static JsonDocument ParseDocument(string json) =>
        JsonDocument.Parse(json, DocumentOptions);

    public static JsonSerializerOptions CreateOptions(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
            TypeInfoResolver = WithInitPropertyDefaults(resolver),
        };
    }

    public static IJsonTypeInfoResolver WithInitPropertyDefaults(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        return resolver.WithAddedModifier(PreserveInitPropertyDefaults);
    }

    private static void PreserveInitPropertyDefaults(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object ||
            typeInfo.CreateObject is not null ||
            typeInfo.Type.IsValueType)
        {
            return;
        }

        // System.Text.Json source generation synthesizes a parameterized object initializer for types
        // with init-only properties, which passes default(T) for omitted JSON properties and overwrites
        // C# property initializers (e.g. = [], = "", = true). Calling the parameterless constructor
        // plus property setters preserves initializers while keeping all compile-time converters/AOT metadata.
        var defaultCtor = typeInfo.Type.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            Type.EmptyTypes,
            modifiers: null);
        if (defaultCtor is null)
        {
            return;
        }

        typeInfo.CreateObject = () => defaultCtor.Invoke(null);
        foreach (var property in typeInfo.Properties)
        {
            if (property.Set is not null &&
                property.AttributeProvider is PropertyInfo propertyInfo &&
                propertyInfo.SetMethod is { } setter)
            {
                property.Set = (obj, value) => setter.Invoke(obj, [value]);
            }
        }
    }
}
