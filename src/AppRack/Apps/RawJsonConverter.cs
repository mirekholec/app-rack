using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppRack.Apps;

/// <summary>
/// Writes a string that already holds JSON as a nested value instead of a quoted string. The value is not parsed
/// again: the API validates it on write and the database checks it (<c>json_valid</c>).
/// </summary>
public sealed class RawJsonConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.GetRawText();
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value, skipInputValidation: true);
}
