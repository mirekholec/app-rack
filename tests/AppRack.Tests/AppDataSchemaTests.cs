using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AppRack.Apps;
using AppRack.Data;
using AppRack.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AppRack.Tests;

/// <summary>
/// The schema of each document type (Apps/Schemas/{app}/{type}.schema.json) is the contract between the mini app
/// that writes the data and the MCP tools that read it. The server checks every stored document against it; these
/// tests keep the registry, schemas, examples, apps and tool models in sync with it.
/// </summary>
public sealed partial class AppDataSchemaTests
{
    [Fact]
    public void EveryRegisteredTypeHasSchemaAndExample()
    {
        foreach (var type in AppDataTypes.All)
        {
            Assert.True(File.Exists(SchemaPath(type.App, type.Type)), $"Missing schema for {type.App}/{type.Type}.");
            Assert.True(File.Exists(Examples.PathOf(type.App, type.Type)), $"Missing example for {type.App}/{type.Type}.");
        }
    }

    [Fact]
    public void EverySchemaFileBelongsToARegisteredType()
    {
        foreach (var file in Directory.GetFiles(Repository.Schemas, "*.json", SearchOption.AllDirectories).Where(file => Path.GetFileName(file) != "types.json"))
        {
            var app = Path.GetFileName(Path.GetDirectoryName(file))!;
            var type = Path.GetFileName(file).Split('.')[0];
            Assert.True(AppDataTypes.Find(app, type) is not null, $"{Path.GetRelativePath(Repository.Root, file)} has no entry in types.json.");
        }
    }

    [Fact]
    public void ExamplesMatchTheirSchemas()
    {
        foreach (var type in AppDataTypes.All)
        {
            var errors = type.Validate(Examples.JsonOf(type.App, type.Type));
            Assert.True(errors.Count == 0, $"Example of {type.App}/{type.Type} does not match its schema: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public void ExamplesUseEveryProperty()
    {
        // An example with every property is what the model tests and the MCP tool tests run on.
        foreach (var type in AppDataTypes.All)
        {
            var schema = JsonNode.Parse(File.ReadAllText(SchemaPath(type.App, type.Type)))!;
            var missing = UnusedProperties(schema, [JsonNode.Parse(Examples.JsonOf(type.App, type.Type))], "").ToList();
            Assert.True(missing.Count == 0, $"Example of {type.App}/{type.Type} must use every property of the schema (optional ones too), missing:\n{string.Join("\n", missing)}");
        }
    }

    [Fact]
    public void InitialDataMatchesSchemas()
    {
        var embedded = InitialData.FromAssembly().Documents;
        var file = InitialData.Parse(File.ReadAllText(Path.Combine(Repository.Source, "Data", "Seed", "app-data.json"))).Documents;
        Assert.Equal(file.Count, embedded.Count);

        var addresses = new HashSet<string>();
        foreach (var document in embedded)
        {
            var address = $"{document.App}/{document.Type}/{document.Key}";
            Assert.True(addresses.Add(address), $"Initial data has {address} twice.");

            var type = AppDataTypes.Find(document.App, document.Type);
            Assert.True(type is not null, $"Initial document {address} has a type that is not in types.json.");
            Assert.True(type.TryParseKey(document.Key, out var date), $"Initial document {address} has an invalid key.");
            Assert.True(type.Key == AppDataKeyKind.Id || date == document.Date, $"Initial document {address} must have the date {date}.");

            var errors = type.Validate(document.Value);
            Assert.True(errors.Count == 0, $"Initial document {address} does not match its schema: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public void ModelsMirrorTheirSchemas()
    {
        var models = Models();
        Assert.NotEmpty(models);

        foreach (var (model, attribute) in models)
        {
            Assert.True(AppDataTypes.Find(attribute.App, attribute.Type) is not null, $"{model.Name} points to an unregistered type.");
            var schema = JsonNode.Parse(File.ReadAllText(SchemaPath(attribute.App, attribute.Type)))!;
            var version = schema["properties"]?["version"]?["const"]?.GetValue<int>() ?? 0;
            Assert.True(version == attribute.Version, $"{model.Name} is written for version {attribute.Version}, the schema has {version}.");

            var problems = MirrorProblems(model, schema, model.Name).ToList();
            Assert.True(problems.Count == 0, $"{model.Name} does not mirror Apps/Schemas/{attribute.App}/{attribute.Type}.schema.json:\n{string.Join("\n", problems)}");
        }
    }

    [Fact]
    public void ExamplesRoundTripThroughTheirModels()
    {
        // Read the example as MCP does, write it back as an MCP command would: nothing may get lost or become invalid.
        foreach (var (model, attribute) in Models())
        {
            var type = AppDataTypes.Find(attribute.App, attribute.Type)!;
            var example = Examples.JsonOf(type.App, type.Type);
            var item = Item(type, example);

            var value = item.ReadAs(model);
            WriteAs(model).Invoke(null, [item, value, DateTime.UtcNow]);

            var errors = type.Validate(item.Value);
            Assert.True(errors.Count == 0, $"{model.Name} writes the example in a form its schema rejects: {string.Join("; ", errors)}");
            Assert.Equal(Paths(JsonNode.Parse(example)), Paths(JsonNode.Parse(item.Value)));
            Assert.Equal(attribute.Version, item.SchemaVersion);
        }
    }

    [Fact]
    public void ModelsRejectDocumentsWithoutRequiredValues()
    {
        // A missing value must be an error, never an empty string the MCP tool would return as if it were real data.
        foreach (var (model, attribute) in Models())
        {
            var type = AppDataTypes.Find(attribute.App, attribute.Type)!;
            var schema = JsonNode.Parse(File.ReadAllText(SchemaPath(type.App, type.Type)))!;
            var example = JsonNode.Parse(Examples.JsonOf(type.App, type.Type))!.AsObject();

            foreach (var name in Required(schema).Where(name => name != "version"))
            {
                var broken = example.DeepClone().AsObject();
                broken.Remove(name);
                Assert.Throws<InvalidDataException>(() => Item(type, broken.ToJsonString()).ReadAs(model));
            }

            var otherVersion = example.DeepClone().AsObject();
            otherVersion["version"] = attribute.Version + 1;
            Assert.Throws<InvalidDataException>(() => Item(type, otherVersion.ToJsonString()).ReadAs(model));
        }
    }

    [Fact]
    public async Task DatabaseStoresOnlyDocumentsThatMatchTheirSchema()
    {
        // The last line of defence for every write path: the API, MCP commands and initial data.
        await using var factory = new AppRackFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;

        db.AppData.Add(new AppDataItem
        {
            Id = Guid.NewGuid(), App = "quickstart", Type = "tips", Key = AppDataQueries.DefaultKey,
            Value = """{"version":1,"tips":[{"title":"No id"}]}""", Revision = 1, SchemaVersion = 1, Created = now, Updated = now
        });

        var exception = await Assert.ThrowsAsync<InvalidAppDataException>(() => db.SaveChangesAsync());
        Assert.Contains("/tips/0", string.Join(" ", exception.Errors));
        Assert.Equal("quickstart/tips/default", exception.Address);
    }

    [Fact]
    public void AppsUseOnlyRegisteredTypes()
    {
        foreach (var file in Directory.GetFiles(Repository.WwwRoot, "*.js", SearchOption.AllDirectories))
        {
            // Comment lines hold usage examples, not real calls.
            var source = string.Join("\n", File.ReadAllLines(file).Where(line => !line.TrimStart().StartsWith("//")));
            var apps = StorageCreate().Matches(source).Select(match => match.Groups[1].Value).ToList();
            var types = TypeConstant().Matches(source).Select(match => match.Groups[1].Value).ToList();
            var name = Path.GetRelativePath(Repository.WwwRoot, file);

            Assert.All(apps, app => Assert.True(AppDataTypes.All.Any(type => type.App == app), $"{name}: app '{app}' is not in types.json."));
            Assert.All(types, type => Assert.True(
                apps.Any(app => AppDataTypes.Find(app, type) is not null),
                $"{name}: type '{type}' is not registered for {string.Join(", ", apps)}."));
        }
    }

    [Fact]
    public void ToolsReachDocumentsOnlyThroughModels()
    {
        // Raw JSON or a query by app and type name would bypass the model, its schema check and its version check.
        var violations = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Repository.Source, "Tools"), "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (RawDocumentAccess().Match(lines[index]) is { Success: true } match)
                {
                    violations.Add($"{Path.GetRelativePath(Repository.Root, file)}:{index + 1}: {match.Value.Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "MCP tools read documents with ForDocument<TModel>/ForType<TModel> and ReadAs<TModel>, and write with WriteAs:\n"
            + string.Join("\n", violations));
    }

    private static List<(Type Model, AppDataSchemaAttribute Attribute)> Models() =>
        [.. typeof(AppDataSchemaAttribute).Assembly.GetTypes()
            .Select(model => (Model: model, Attribute: model.GetCustomAttribute<AppDataSchemaAttribute>()!))
            .Where(pair => pair.Attribute is not null)];

    private static AppDataItem Item(AppDataType type, string json) => new()
    {
        App = type.App,
        Type = type.Type,
        Key = Examples.AddressOf(type.Key).Key,
        Value = json,
        SchemaVersion = JsonNode.Parse(json)?["version"]?.GetValue<int>() ?? 0,
        Revision = 1
    };

    private static MethodInfo WriteAs(Type model) =>
        typeof(AppDataModels).GetMethod(nameof(AppDataModels.WriteAs))!.MakeGenericMethod(model);

    // The model has the same properties as the schema, with matching types, "required" and nullability, also in nested
    // objects, lists and maps.
    private static IEnumerable<string> MirrorProblems(Type type, JsonNode schema, string path)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var kinds = SchemaTypes(schema);

        if (kinds.Contains("array"))
        {
            return ElementType(type) is { } element
                ? schema["items"] is JsonObject items ? MirrorProblems(element, items, path + "[]") : []
                : [$"{path}: the schema has an array, the model has {type.Name}."];
        }

        if (kinds.Contains("object"))
        {
            if (schema["properties"] is JsonObject properties)
            {
                return ObjectProblems(type, schema, properties, path);
            }

            return DictionaryValueType(type) is { } value
                ? schema["additionalProperties"] is JsonObject additional ? MirrorProblems(value, additional, path + ".*") : []
                : [$"{path}: the schema has an object of named values, the model needs Dictionary<string, T>, not {type.Name}."];
        }

        var scalar = kinds.Where(kind => kind != "null").ToList();
        if (scalar.Count == 1 && !ScalarFits(scalar[0], schema, type))
        {
            return [$"{path}: the schema has {scalar[0]}{FormatText(schema)}, the model has {type.Name}."];
        }

        return FormatProblem(type, schema) is { } problem ? [$"{path}: {problem}"] : [];
    }

    private static IEnumerable<string> ObjectProblems(Type type, JsonNode schema, JsonObject properties, string path)
    {
        var required = Required(schema);
        var modelProperties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance).ToDictionary(JsonName);
        var nullability = new NullabilityInfoContext();

        foreach (var name in properties.Select(property => property.Key).Where(name => !modelProperties.ContainsKey(name)))
        {
            yield return $"{path}.{name}: missing in the model.";
        }

        foreach (var (name, property) in modelProperties)
        {
            if (properties[name] is not { } propertySchema)
            {
                yield return $"{path}.{name}: not in the schema.";
                continue;
            }

            var isRequired = required.Contains(name);
            if (isRequired != property.IsDefined(typeof(RequiredMemberAttribute)))
            {
                yield return isRequired
                    ? $"{path}.{name}: the schema requires it, mark the property `required`."
                    : $"{path}.{name}: optional in the schema, remove `required` and make it nullable.";
            }

            var mayBeNull = !isRequired || SchemaTypes(propertySchema).Contains("null");
            var isNullable = nullability.Create(property).ReadState == NullabilityState.Nullable;
            if (mayBeNull != isNullable)
            {
                yield return mayBeNull
                    ? $"{path}.{name}: the schema allows it to be missing or null, make it nullable."
                    : $"{path}.{name}: the schema always has a value, make it non-nullable.";
            }

            foreach (var problem in MirrorProblems(property.PropertyType, propertySchema, $"{path}.{name}"))
            {
                yield return problem;
            }
        }
    }

    private static bool ScalarFits(string kind, JsonNode schema, Type type) => kind switch
    {
        "string" => type == typeof(string) || type == typeof(Guid) || type == typeof(DateOnly) || type == typeof(DateTimeOffset)
            || type == typeof(TimeOnly) || (type.IsEnum && schema["enum"] is not null),
        "integer" => type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte),
        "number" => type == typeof(double) || type == typeof(decimal) || type == typeof(float),
        "boolean" => type == typeof(bool),
        _ => true
    };

    // A typed value needs the format that guarantees it can be parsed; otherwise the schema accepts strings the model
    // cannot read.
    private static string? FormatProblem(Type type, JsonNode schema)
    {
        var format = schema["format"]?.GetValue<string>();
        if (type == typeof(DateTime))
        {
            return "use DateTimeOffset (format date-time) or DateOnly (format date), not DateTime.";
        }

        var needed = type == typeof(Guid) ? "uuid"
            : type == typeof(DateOnly) ? "date"
            : type == typeof(DateTimeOffset) ? "date-time"
            : type == typeof(TimeOnly) ? "time"
            : null;
        return needed is not null && format != needed ? $"{type.Name} needs \"format\": \"{needed}\" in the schema." : null;
    }

    private static string FormatText(JsonNode schema) =>
        schema["format"]?.GetValue<string>() is { } format ? $" ({format})" : "";

    private static HashSet<string> SchemaTypes(JsonNode schema) => schema["type"] switch
    {
        JsonValue value => [value.GetValue<string>()],
        JsonArray array => [.. array.Select(item => item!.GetValue<string>())],
        _ => []
    };

    private static HashSet<string> Required(JsonNode schema) =>
        [.. schema["required"]?.AsArray().Select(name => name!.GetValue<string>()) ?? []];

    private static string JsonName(PropertyInfo property) =>
        property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    private static Type? ElementType(Type type) =>
        type == typeof(string) || DictionaryValueType(type) is not null ? null
        : type.IsArray ? type.GetElementType()
        : type.GetInterfaces().Append(type)
            .FirstOrDefault(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];

    private static Type? DictionaryValueType(Type type) =>
        type.GetInterfaces().Append(type)
            .FirstOrDefault(candidate => candidate.IsGenericType
                && (candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>) || candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
                && candidate.GetGenericArguments()[0] == typeof(string))
            ?.GetGenericArguments()[1];

    // Schema properties that none of the instances (the example, its list items or map values) uses.
    private static IEnumerable<string> UnusedProperties(JsonNode schema, IReadOnlyList<JsonNode?> instances, string path)
    {
        if (schema["properties"] is JsonObject properties)
        {
            var objects = instances.OfType<JsonObject>().ToList();
            foreach (var (name, propertySchema) in properties)
            {
                var values = objects.Where(instance => instance.ContainsKey(name)).Select(instance => instance[name]).ToList();
                var propertyPath = $"{path}/{name}";
                if (values.Count == 0)
                {
                    yield return propertyPath;
                    continue;
                }

                foreach (var unused in UnusedProperties(propertySchema!, values, propertyPath))
                {
                    yield return unused;
                }
            }
        }

        if (schema["items"] is JsonObject items)
        {
            var elements = instances.OfType<JsonArray>().SelectMany(array => array).ToList();
            if (elements.Count == 0)
            {
                yield return $"{path}/0 (the list is empty)";
                yield break;
            }

            foreach (var unused in UnusedProperties(items, elements, $"{path}/0"))
            {
                yield return unused;
            }
        }

        if (schema["additionalProperties"] is JsonObject additional)
        {
            var values = instances.OfType<JsonObject>().SelectMany(instance => instance.Select(pair => pair.Value)).ToList();
            if (values.Count == 0)
            {
                yield return $"{path}/* (the object is empty)";
                yield break;
            }

            foreach (var unused in UnusedProperties(additional, values, $"{path}/*"))
            {
                yield return unused;
            }
        }
    }

    // Every property path of a document, lists as [] (e.g. "tips[].title"), to compare a document before and after
    // a round trip through its model.
    private static SortedSet<string> Paths(JsonNode? node, string path = "", SortedSet<string>? paths = null)
    {
        paths ??= [];
        switch (node)
        {
            case JsonObject value:
                foreach (var (name, child) in value)
                {
                    paths.Add($"{path}.{name}");
                    Paths(child, $"{path}.{name}", paths);
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    Paths(child, path + "[]", paths);
                }

                break;
        }

        return paths;
    }

    private static string SchemaPath(string app, string type) => Path.Combine(Repository.Schemas, app, $"{type}.schema.json");

    [GeneratedRegex("""AppRackStorage\.create\("([^"]+)"\)""")]
    private static partial Regex StorageCreate();

    [GeneratedRegex(@"[A-Z_]+_TYPE\s*=\s*""([^""]+)""")]
    private static partial Regex TypeConstant();

    [GeneratedRegex(@"JsonSerializer\.Deserialize|JsonDocument|JsonNode|JsonElement|\.Live\(|\.App\s*==|\.Type\s*==|\.Value\s*=(?![=>])|ExecuteUpdate|ExecuteDelete|ExecuteSql|SqlQuery|FromSql")]
    private static partial Regex RawDocumentAccess();
}
