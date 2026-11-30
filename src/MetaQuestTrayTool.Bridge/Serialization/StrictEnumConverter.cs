using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Bridge.Serialization;

/// <summary>
/// Enums travel as their exact, case-sensitive declared name. The framework converter also accepts integers,
/// case variants and comma lists ("A, B" parses to A|B, which can alias another defined member); this one accepts
/// one declared name and nothing else.
/// </summary>
internal sealed class StrictEnumConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(StrictEnumConverter<>).MakeGenericType(typeToConvert))!;
}

internal sealed class StrictEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly Dictionary<string, T> ByName = Enum.GetValues<T>()
        .ToDictionary(value => value.ToString(), value => value, StringComparer.Ordinal);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("enum values must be names");
        }

        var name = reader.GetString();
        if (name is null || !ByName.TryGetValue(name, out var value))
        {
            throw new JsonException("not a declared name");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        if (!Enum.IsDefined(value))
        {
            throw new JsonException("undefined enum value");
        }

        writer.WriteStringValue(value.ToString());
    }
}
