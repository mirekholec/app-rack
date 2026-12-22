using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppRack.Tests.Infrastructure;
using AppRack.Tools;
using AppRack.Tools.Errors;
using Json.Schema;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// The Skills extension is experimental in the SDK (MCPEXP005).
#pragma warning disable MCPEXP005

namespace AppRack.Tests;

/// <summary>Conventions of the MCP server, checked for every tool at once.</summary>
public sealed partial class McpServerTests
{
    /// <summary>A tool name starts with a verb that says what it returns or changes.</summary>
    private static readonly string[] Verbs = ["get", "list", "search", "add", "update", "move", "delete", "complete"];

    [Fact]
    public async Task ServerInfoFollowsConventions()
    {
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        var info = client.ServerInfo;

        Assert.NotNull(info);
        Assert.Equal("app-rack", info.Name);
        Assert.Equal("App Rack", info.Title);
        Assert.Matches(@"^\d+\.\d+\.\d+$", info.Version);
        Assert.Equal(McpSetup.ServerVersion, info.Version);
    }

    [Fact]
    public async Task EveryToolIsNamedAndDescribed()
    {
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        var tools = await client.ListToolsAsync();

        Assert.NotEmpty(tools);
        Assert.All(tools.Select(tool => tool.ProtocolTool), tool =>
        {
            Assert.Matches(ToolName(), tool.Name);
            Assert.Contains(tool.Name.Split('-')[0], Verbs);
            Assert.False(string.IsNullOrWhiteSpace(tool.Title), $"{tool.Name} has no title.");
            Assert.True(tool.Description?.Length >= 40, $"{tool.Name} needs a description useful for the model.");
            Assert.NotNull(tool.Annotations?.ReadOnlyHint);
            Assert.NotNull(tool.OutputSchema);
        });
    }

    [Fact]
    public void ToolFolderClassAndNameMatch()
    {
        foreach (var (type, attribute) in ToolMethods().Select(method => (method.DeclaringType!, method.GetCustomAttribute<McpServerToolAttribute>()!)))
        {
            var pascal = string.Concat(attribute.Name!.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
            Assert.Equal($"AppRack.Tools.{pascal}.{pascal}Tool", type.FullName);
        }
    }

    [Fact]
    public void NoToolOutputContainsDateTime()
    {
        // DateTime serializes without an offset unless its Kind is UTC; clients then reject the whole response.
        // Use DateTimeOffset or DateOnly in tool outputs.
        var violations = ToolMethods()
            .SelectMany(method => FindDateTime(UnwrapTask(method.ReturnType), method.GetCustomAttribute<McpServerToolAttribute>()!.Name!, []))
            .ToList();

        Assert.True(violations.Count == 0, "Tool outputs must not contain DateTime:\n" + string.Join("\n", violations));
    }

    [Fact]
    public async Task EveryToolHasExamplesThatMatchItsSchemas()
    {
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        var tools = await client.ListToolsAsync();

        foreach (var tool in tools.Select(tool => tool.ProtocolTool))
        {
            var examples = ToolExampleAttribute.All.GetValueOrDefault(tool.Name) ?? [];
            Assert.True(examples.Length > 0, $"{tool.Name} needs at least one [ToolExample] for /docs.");

            foreach (var example in examples)
            {
                AssertValid(tool.InputSchema, example.Input, $"{tool.Name}, example \"{example.Title}\", input");
                AssertValid(tool.OutputSchema!.Value, example.Output, $"{tool.Name}, example \"{example.Title}\", output");
            }
        }
    }

    [Fact]
    public async Task DocsListEveryTool()
    {
        await using var factory = new AppRackFactory();
        var html = await (await factory.SignInAsync()).GetStringAsync("/docs");

        Assert.All(ToolExampleAttribute.All.Keys, name => Assert.Contains($"id=\"{name}\"", html));
        Assert.Contains("href=\"#connect\"", html);
        Assert.Contains("href=\"#reference\"", html);
        Assert.Contains("href=\"#skills\"", html);
        Assert.Contains("href=\"#errors\"", html);
        Assert.All(SkillFolders(), name => Assert.Contains($"id=\"skill-{name}\"", html));
    }

    [Fact]
    public async Task EverySkillFolderIsServedAndVerifies()
    {
        // Skills extension (SEP-2640): skills/list gives each skill with a manifest of its files, and every file is a
        // skill:// resource whose bytes match the digest in the manifest.
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        Assert.True(client.ServerCapabilities.SupportsSkills());

        var skills = await client.ListSkillsAsync();

        Assert.Equal(SkillFolders(), skills.Select(skill => skill.Name).Order(StringComparer.Ordinal));
        foreach (var skill in skills)
        {
            Assert.Equal($"skill://{skill.Name}/SKILL.md", skill.Uri);
            Assert.True(skill.Description?.Length >= 40, $"{skill.Name} needs a description that says when to use it.");
            Assert.NotEmpty(skill.Resources.Entries!);
            foreach (var file in skill.Resources.Entries!)
            {
                var result = await client.ReadSkillResourceAsync(skill, file.Uri);
                Assert.NotEmpty(result.Contents);
            }
        }
    }

    [Fact]
    public async Task SkillsNameOnlyToolsTheServerHas()
    {
        // A skill tells the assistant which tools to call, so a renamed or removed tool must not leave it outdated.
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        var tools = (await client.ListToolsAsync()).Select(tool => tool.Name).ToHashSet();

        foreach (var file in Directory.GetFiles(McpSetup.SkillsDirectory, "*.md", SearchOption.AllDirectories))
        {
            foreach (Match mention in ToolMention().Matches(File.ReadAllText(file)))
            {
                Assert.True(tools.Contains(mention.Groups[1].Value), $"{Path.GetFileName(file)} names the tool {mention.Value}, which the server does not have.");
            }
        }
    }

    private static IEnumerable<string> SkillFolders() =>
        Directory.GetDirectories(McpSetup.SkillsDirectory)
            .Where(folder => File.Exists(Path.Combine(folder, "SKILL.md")))
            .Select(folder => Path.GetFileName(folder))
            .Order(StringComparer.Ordinal);

    private static void AssertValid(JsonElement schema, string json, string what)
    {
        var result = JsonSchema.FromText(schema.GetRawText()).Evaluate(
            JsonDocument.Parse(json).RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });
        var errors = (result.Details ?? [])
            .Where(detail => detail.Errors is not null)
            .SelectMany(detail => detail.Errors!.Select(error => $"{detail.InstanceLocation}: {error.Value}"));
        Assert.True(result.IsValid, $"{what} does not match the schema: {string.Join("; ", errors)}");
    }

    [Fact]
    public async Task GetQuickStartTipsReturnsTipsInOrder()
    {
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();

        var empty = await client.CallToolAsync("get-quick-start-tips");
        Assert.NotEqual(true, empty.IsError);
        Assert.Equal("""{"tips":[]}""", JsonSerializer.Serialize(empty.StructuredContent));

        await factory.SaveDocumentAsync("quickstart", "tips", "default", """
            {"version":1,"tips":[
              {"id":"6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44","title":"First","description":"One"},
              {"id":"0b2d7c1a-5e3f-4a8b-9c6d-1e2f3a4b5c6d","title":"Second","description":"Two"}
            ]}
            """);
        var result = await client.CallToolAsync("get-quick-start-tips");
        var tips = JsonSerializer.SerializeToElement(result.StructuredContent).GetProperty("tips");

        Assert.Equal(["First", "Second"], tips.EnumerateArray().Select(tip => tip.GetProperty("title").GetString()));
        Assert.Equal("6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44", tips[0].GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("""{"version":99,"tips":[]}""", "format version 99")]
    [InlineData("""{"version":1,"tips":[{"id":"6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44","title":"No description"}]}""", "description")]
    public async Task StoredDataTheToolCannotReadIsAToolError(string stored, string expected)
    {
        // Data written before the schema check, or by another version of the app: an error, never empty values.
        await using var factory = new AppRackFactory();
        await using var client = await factory.ConnectMcpAsync();
        await factory.SaveDocumentAsync("quickstart", "tips", "default", """{"version":1,"tips":[]}""");
        await factory.OverwriteStoredDocumentAsync("quickstart", "tips", "default", stored);

        var result = await client.CallToolAsync("get-quick-start-tips");

        Assert.True(result.IsError);
        var error = JsonSerializer.Serialize(result.Content);
        Assert.Contains("INTERNAL_ERROR", error);
        Assert.Contains(expected, error);
    }

    [Fact]
    public async Task EveryToolWorksOnTheExampleData()
    {
        // Every tool runs with each of its example inputs on a database holding the example of every document type:
        // whatever a tool reads from the data has to map, and its result has to match its output schema.
        foreach (var (name, examples) in ToolExampleAttribute.All)
        {
            await using var factory = new AppRackFactory(Examples.AsInitialData());
            await using var client = await factory.ConnectMcpAsync();
            var tool = (await client.ListToolsAsync()).Single(tool => tool.Name == name).ProtocolTool;

            foreach (var example in examples)
            {
                var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(example.Input);
                var result = await client.CallToolAsync(name, arguments);
                var what = $"{name}, example \"{example.Title}\", on the example data";

                if (result.IsError == true)
                {
                    // An example may ask for a record the example data does not have; anything else is a bug.
                    var error = JsonSerializer.Serialize(result.Content);
                    Assert.True(error.Contains(ToolErrorCodes.ResourceNotFound), $"{what} failed: {error}");
                    continue;
                }

                AssertValid(tool.OutputSchema!.Value, JsonSerializer.Serialize(result.StructuredContent), $"{what}, output");
            }
        }
    }

    internal static IEnumerable<MethodInfo> ToolMethods() =>
        typeof(McpSetup).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>() is not null);

    private static Type UnwrapTask(Type type) =>
        type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            ? type.GetGenericArguments()[0]
            : type;

    private static IEnumerable<string> FindDateTime(Type type, string path, HashSet<Type> visited)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(DateTime))
        {
            return [path];
        }

        if (type.IsArray)
        {
            return FindDateTime(type.GetElementType()!, path + "[]", visited);
        }

        if (type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
        {
            return type.GetGenericArguments().SelectMany(argument => FindDateTime(argument, path + "[]", visited));
        }

        if (type.IsPrimitive || type.IsEnum || type.Namespace?.StartsWith("System") == true || !visited.Add(type))
        {
            return [];
        }

        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .SelectMany(property => FindDateTime(property.PropertyType, $"{path}.{property.Name}", visited));
    }

    [GeneratedRegex("^[a-z]+(-[a-z0-9]+)+$")]
    private static partial Regex ToolName();

    // A tool name in backticks that starts with a tool verb, such as `get-quick-start-tips`.
    [GeneratedRegex("`((?:get|list|search|add|update|move|delete|complete)(?:-[a-z0-9]+)+)`")]
    private static partial Regex ToolMention();
}
