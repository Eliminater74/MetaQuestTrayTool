using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Models;

/// <summary>
/// Reads any JSON token into a string property without failing: a string stays as it is, a number or boolean
/// becomes its text, null stays null, and an object or array is skipped and read as null. Used for values that a
/// newer build, an older build or a hand edit may write in an unexpected shape, so one odd value cannot make the
/// whole settings.json unreadable (the global JsonStringEnumConverter throws on an unknown enum name).
/// </summary>
public sealed class LenientStringJsonConverter : JsonConverter<string?>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                using (var document = JsonDocument.ParseValue(ref reader))
                {
                    return document.RootElement.GetRawText();
                }

            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            case JsonTokenType.StartObject:
            case JsonTokenType.StartArray:
                reader.Skip();
                return null;
            default:
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}
