using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppRack.Tools.Errors;

/// <summary>
/// The single error shape of all tools. <see cref="ToolErrorFilter"/> returns it as JSON in one text block with
/// <c>isError: true</c>. Texts are technical messages for the model, in English.
/// </summary>
public sealed record ToolError
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>One of <see cref="ToolErrorCodes"/>.</summary>
    public required string Code { get; init; }

    public required string Message { get; init; }

    /// <summary>What the model should do next, e.g. "provide a valid id".</summary>
    public required string Recovery { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

public static class ToolErrorCodes
{
    /// <summary>The input breaks a rule of the tool.</summary>
    public const string ValidationFailed = "VALIDATION_FAILED";

    /// <summary>The requested record does not exist.</summary>
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";

    /// <summary>Unexpected failure or broken stored data; retrying will not help.</summary>
    public const string InternalError = "INTERNAL_ERROR";
}
