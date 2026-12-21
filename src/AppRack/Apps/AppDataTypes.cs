using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AppRack.Data;
using Json.Schema;

namespace AppRack.Apps;

/// <summary>Shape of a document key and the <c>Date</c> derived from it.</summary>
public enum AppDataKeyKind
{
    /// <summary>The only document of the type, key <c>default</c>, no date.</summary>
    Singleton,

    /// <summary>A day <c>YYYY-MM-DD</c>; <c>Date</c> is that day.</summary>
    Day,

    /// <summary>A month <c>YYYY-MM</c>; <c>Date</c> is its first day.</summary>
    Month,

    /// <summary>
    /// A record with an ID: assigned by the server (<c>POST</c>) or sent by the app as a lowercase UUID (<c>PUT</c>).
    /// <c>Date</c> is the day it was created.
    /// </summary>
    Id
}

/// <summary>A document type from <c>Apps/Schemas/types.json</c> with its schema <c>Apps/Schemas/{App}/{Type}.schema.json</c>.</summary>
public sealed partial record AppDataType(string App, string Type, AppDataKeyKind Key)
{
    private const int MaxReportedErrors = 5;

    private static readonly EvaluationOptions Evaluation = new()
    {
        OutputFormat = OutputFormat.List,
        RequireFormatValidation = true
    };

    /// <summary>The contract between the mini app that writes the documents and the MCP tools that read them.</summary>
    public required JsonSchema Schema { get; init; }

    /// <summary>
    /// Checks a document against the schema of the type. Returns the problems as
    /// <c>{location}: {message}</c> (at most a few), or an empty list when the document is valid.
    /// </summary>
    public IReadOnlyList<string> Validate(JsonElement document)
    {
        var result = Schema.Evaluate(document, Evaluation);
        if (result.IsValid)
        {
            return [];
        }

        var errors = (result.Details ?? [])
            .Where(detail => detail.Errors is not null)
            .SelectMany(detail => detail.Errors!.Select(error => (Location: detail.InstanceLocation.ToString(), Message: error.Value)))
            .Distinct()
            .ToList();

        // "/tips: Some items do not match" only repeats what "/tips/0/id: ..." says precisely; keep the precise ones.
        var precise = errors
            .Where(error => !errors.Any(other => other.Location.StartsWith(error.Location + "/", StringComparison.Ordinal)))
            .Take(MaxReportedErrors)
            .Select(error => $"{Location(error.Location)}: {error.Message}")
            .ToList();
        return precise.Count > 0 ? precise : ["the document does not match the schema"];
    }

    /// <inheritdoc cref="Validate(JsonElement)"/>
    public IReadOnlyList<string> Validate(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Validate(document.RootElement);
    }

    private static string Location(string pointer) => pointer.Length == 0 ? "/" : pointer;

    /// <summary>Checks the key and derives <c>Date</c> from it (<c>null</c> for singleton and ID keys).</summary>
    public bool TryParseKey(string? key, out DateOnly? date)
    {
        date = null;
        switch (Key)
        {
            case AppDataKeyKind.Singleton:
                return key == AppDataQueries.DefaultKey;
            case AppDataKeyKind.Id:
                return key is not null && IdPattern().IsMatch(key);
            case AppDataKeyKind.Day when TryParseDate(key, out var day):
                date = day;
                return true;
            case AppDataKeyKind.Month when TryParseDate(key + "-01", out var month):
                date = month;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")]
    private static partial Regex IdPattern();
}

/// <summary>
/// Registry of mini app document types. The API rejects any type that is not listed in
/// <c>Apps/Schemas/types.json</c>. The registry and every schema are embedded in the assembly; a registered type
/// without a schema stops the app.
/// </summary>
public static partial class AppDataTypes
{
    public const string ResourceName = "AppRack.AppDataTypes.json";

    private const string SchemaResourcePrefix = "AppRack.Schemas.";

    private static readonly Lazy<IReadOnlyDictionary<(string App, string Type), AppDataType>> Registry = new(Load);

    public static IReadOnlyList<AppDataType> All => [.. Registry.Value.Values];

    public static AppDataType? Find(string? app, string? type) =>
        app is not null && type is not null && Registry.Value.TryGetValue((app, type), out var dataType) ? dataType : null;

    private static IReadOnlyDictionary<(string App, string Type), AppDataType> Load()
    {
        using var stream = typeof(AppDataTypes).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Type registry '{ResourceName}' is missing from the assembly.");
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
        };
        var apps = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Definition>>>(stream, options)
            ?? throw new InvalidOperationException("Type registry is empty.");

        var schemas = SchemaResources();
        var registry = new Dictionary<(string, string), AppDataType>();
        foreach (var (app, types) in apps)
        {
            foreach (var (type, definition) in types)
            {
                if (!NamePattern().IsMatch(app) || !NamePattern().IsMatch(type) || definition.Key is not { } key)
                {
                    throw new InvalidOperationException($"Invalid data type '{app}/{type}' in the registry.");
                }

                if (!schemas.TryGetValue($"{app}/{type}.schema.json", out var resource))
                {
                    throw new InvalidOperationException($"Data type '{app}/{type}' has no schema Apps/Schemas/{app}/{type}.schema.json.");
                }

                registry.Add((app, type), new AppDataType(app, type, key) { Schema = LoadSchema(resource) });
            }
        }

        return registry;
    }

    // Resource names keep the folder of the schema: "AppRack.Schemas.quickstart/tips.schema.json" (a backslash when
    // built on Windows).
    private static Dictionary<string, string> SchemaResources() =>
        typeof(AppDataTypes).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(SchemaResourcePrefix, StringComparison.Ordinal))
            .ToDictionary(name => name[SchemaResourcePrefix.Length..].Replace('\\', '/'), name => name);

    private static JsonSchema LoadSchema(string resource)
    {
        using var stream = typeof(AppDataTypes).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    }

    [GeneratedRegex("^[a-z0-9-]{1,100}$")]
    private static partial Regex NamePattern();

    // An unknown property (a typo) must fail, not be silently ignored.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class Definition
    {
        [JsonPropertyName("key")]
        public AppDataKeyKind? Key { get; init; }
    }
}
