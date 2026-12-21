namespace AppRack.Apps;

/// <summary>
/// Marks a model through which MCP tools read and write a mini app document (<see cref="AppDataModels"/>). The data
/// format is defined by <c>Apps/Schemas/{App}/{Type}.schema.json</c> and the model mirrors it: the same properties,
/// <c>required</c> exactly where the schema requires them, nullable exactly where the schema allows a missing value or
/// null, and <see cref="Version"/> equal to the schema's <c>version</c> const. <c>AppDataSchemaTests</c> checks it.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class AppDataSchemaAttribute(string app, string type) : Attribute
{
    public string App { get; } = app;

    public string Type { get; } = type;

    /// <summary>Format version (<c>version</c> in the JSON) this model is written for; 0 for a format without one.</summary>
    public int Version { get; set; }
}
