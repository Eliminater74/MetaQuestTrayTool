using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MetaQuestTrayTool.Bridge.Serialization;

/// <summary>
/// Strict, non-polymorphic JSON for the bridge. Only the concrete type the caller names is ever created: no type
/// discriminators, no <c>object</c> members, no dictionaries keyed by client data. Unknown members, missing required
/// members, integer or undefined enum values, comments, trailing commas, duplicate-looking variants and deep nesting
/// are all rejected.
/// </summary>
public static class BridgeJson
{
    public const int MaxDepth = 16;

    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            MaxDepth = MaxDepth,
            PropertyNameCaseInsensitive = false,
            AllowTrailingCommas = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            WriteIndented = false
        };
        options.Converters.Add(new StrictEnumConverterFactory());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    public static byte[] SerializeToUtf8(object value, Type type) => JsonSerializer.SerializeToUtf8Bytes(value, type, Options);

    public static byte[] SerializeToUtf8<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, Options);

    public static JsonElement ToElement(object value, Type type) => JsonSerializer.SerializeToElement(value, type, Options);

    /// <summary>
    /// Deserializes exactly <typeparamref name="T"/> from UTF-8, refusing invalid UTF-8 and any value that leaves an
    /// enum outside its defined names. Returns false with a short, payload-free reason.
    /// </summary>
    public static bool TryDeserialize<T>(ReadOnlySpan<byte> utf8, out T? value, out string error) where T : class
    {
        value = null;
        try
        {
            _ = Strict.GetCharCount(utf8);
        }
        catch (DecoderFallbackException)
        {
            error = "the message is not valid UTF-8";
            return false;
        }

        if (!TryValidateStructure(utf8, out error))
        {
            return false;
        }

        try
        {
            value = JsonSerializer.Deserialize<T>(utf8, Options);
        }
        catch (JsonException ex)
        {
            error = Describe(ex);
            return false;
        }
        catch (NotSupportedException)
        {
            error = "the message has an unsupported shape";
            return false;
        }

        if (value is null)
        {
            error = "the message is empty";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// One pass over the tokens before any object is created: a single top-level object, no duplicate member names
    /// at any level (the serializer would silently keep the last one), no string longer than
    /// <see cref="Protocol.BridgeProtocol.MaxTextLength"/>, and nesting within <see cref="MaxDepth"/>.
    /// </summary>
    internal static bool TryValidateStructure(ReadOnlySpan<byte> utf8, out string error)
    {
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = MaxDepth
        });
        var names = new Stack<HashSet<string>?>();
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                error = "the message must be one JSON object";
                return false;
            }

            names.Push(new HashSet<string>(StringComparer.Ordinal));
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        names.Push(new HashSet<string>(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.StartArray:
                        names.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        names.Pop();
                        if (names.Count == 0 && reader.Read())
                        {
                            error = "the message has content after its object";
                            return false;
                        }

                        break;
                    case JsonTokenType.PropertyName:
                        var name = reader.GetString() ?? string.Empty;
                        if (name.Length > 128 || names.Peek() is not { } members || !members.Add(name))
                        {
                            error = "the message repeats or misuses a member name";
                            return false;
                        }

                        break;
                    case JsonTokenType.String:
                        if ((reader.HasValueSequence ? reader.ValueSequence.Length : reader.ValueSpan.Length) > Protocol.BridgeProtocol.MaxTextLength * 4
                            || (reader.GetString()?.Length ?? 0) > Protocol.BridgeProtocol.MaxTextLength)
                        {
                            error = "the message has a text value that is too long";
                            return false;
                        }

                        break;
                }
            }
        }
        catch (JsonException)
        {
            error = "the message is not valid JSON";
            return false;
        }
        catch (InvalidOperationException)
        {
            error = "the message is not valid JSON";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Deserializes a payload element into the type the backend's catalog names for the operation. A missing
    /// payload is accepted only for <see cref="Protocol.EmptyRequest"/>.
    /// </summary>
    public static bool TryDeserializePayload(JsonElement? payload, Type type, out object? value, out string error)
    {
        value = null;
        if (payload is null || payload.Value.ValueKind == JsonValueKind.Null)
        {
            if (type == typeof(Protocol.EmptyRequest))
            {
                value = new Protocol.EmptyRequest();
                error = string.Empty;
                return true;
            }

            error = "the operation needs a payload";
            return false;
        }

        if (payload.Value.ValueKind != JsonValueKind.Object)
        {
            error = "the payload must be a JSON object";
            return false;
        }

        try
        {
            value = payload.Value.Deserialize(type, Options);
        }
        catch (JsonException ex)
        {
            error = Describe(ex);
            return false;
        }
        catch (NotSupportedException)
        {
            error = "the payload has an unsupported shape";
            return false;
        }

        if (value is null)
        {
            error = "the payload is empty";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The path of the offending member, never the offending value (it may be arbitrary client text).</summary>
    private static string Describe(JsonException ex)
    {
        var path = string.IsNullOrEmpty(ex.Path) ? "$" : ex.Path;
        if (path.Length > 80)
        {
            path = path[..80];
        }

        return "the message is not a valid bridge message (at " + path + ")";
    }
}
