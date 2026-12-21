using System.Reflection;
using ModelContextProtocol.Server;

namespace AppRack.Tools;

/// <summary>
/// One example call of a tool, shown on /docs. <c>Input</c> is the JSON of the arguments, <c>Output</c> the JSON of the
/// structured result. Tests check both against the tool's input and output schema.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ToolExampleAttribute(string title, string input, string output) : Attribute
{
    public string Title { get; } = title;

    public string Input { get; } = input;

    public string Output { get; } = output;

    /// <summary>Examples of every tool, by tool name.</summary>
    public static IReadOnlyDictionary<string, ToolExampleAttribute[]> All { get; } = typeof(ToolExampleAttribute).Assembly
        .GetTypes()
        .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        .Where(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name is not null)
        .ToDictionary(
            method => method.GetCustomAttribute<McpServerToolAttribute>()!.Name!,
            method => method.GetCustomAttributes<ToolExampleAttribute>().ToArray());
}
