using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppRack.Data;

namespace AppRack.Apps;

/// <summary>
/// The only way MCP tools read and write app documents: through a model marked with <see cref="AppDataSchemaAttribute"/>
/// that mirrors the schema of its type. Reading is strict: a missing required property, a null where the model does
/// not allow it or another format version fails with <see cref="InvalidDataException"/> instead of empty values.
/// </summary>
public static class AppDataModels
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>The document type of a model, from its <see cref="AppDataSchemaAttribute"/>.</summary>
    public static AppDataSchemaAttribute SchemaOf(Type model) =>
        model.GetCustomAttribute<AppDataSchemaAttribute>()
        ?? throw new InvalidOperationException($"{model.Name} has no [AppDataSchema] attribute.");

    /// <summary>The value of a document as <typeparamref name="TModel"/>.</summary>
    public static TModel ReadAs<TModel>(this AppDataItem item) where TModel : class =>
        (TModel)item.ReadAs(typeof(TModel));

    /// <inheritdoc cref="ReadAs{TModel}(AppDataItem)"/>
    public static object ReadAs(this AppDataItem item, Type model)
    {
        var schema = SchemaOf(model);
        var address = $"{item.App}/{item.Type}/{item.Key}";
        if (item.App != schema.App || item.Type != schema.Type)
        {
            throw new InvalidOperationException($"Document {address} cannot be read as {model.Name}, a model of {schema.App}/{schema.Type}.");
        }

        if (item.SchemaVersion != schema.Version)
        {
            throw new InvalidDataException(
                $"Document {address} has format version {item.SchemaVersion}, the MCP server reads version {schema.Version}. "
                + "Open the app once so it converts the data.");
        }

        try
        {
            return JsonSerializer.Deserialize(item.Value, model, JsonOptions)
                ?? throw new InvalidDataException($"Document {address} is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Document {address} does not match the format the MCP server reads: {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Replaces the value of a tracked document with <paramref name="model"/> and bumps its revision. Saving checks the
    /// result against the schema.
    /// </summary>
    public static void WriteAs<TModel>(this AppDataItem item, TModel model, DateTime utcNow) where TModel : class
    {
        var schema = SchemaOf(typeof(TModel));
        if (item.App != schema.App || item.Type != schema.Type)
        {
            throw new InvalidOperationException($"{typeof(TModel).Name} cannot be written to {item.App}/{item.Type}/{item.Key}.");
        }

        item.Value = Serialize(model);
        item.SchemaVersion = schema.Version;
        item.Revision++;
        item.Updated = utcNow;
    }

    /// <summary>The JSON of a model as it is stored.</summary>
    public static string Serialize(object model) => JsonSerializer.Serialize(model, model.GetType(), JsonOptions);
}
