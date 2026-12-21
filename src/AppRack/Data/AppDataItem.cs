namespace AppRack.Data;

/// <summary>
/// One JSON document of a mini app, addressed as <c>{App}/{Type}/{Key}</c>. All mini apps share this single table.
/// Times are UTC.
/// </summary>
public sealed class AppDataItem
{
    public Guid Id { get; set; }

    /// <summary>Mini app name, the same as its folder in wwwroot (e.g. <c>quickstart</c>).</summary>
    public required string App { get; set; }

    /// <summary>Kind of document within the app; every type is listed in <c>Apps/Schemas/types.json</c>.</summary>
    public required string Type { get; set; }

    /// <summary><c>default</c>, a period (<c>2026-12</c>, <c>2026-12-07</c>) or an ID.</summary>
    public required string Key { get; set; }

    /// <summary>The day or the start of the period the document belongs to; <c>null</c> for a singleton.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>The <c>version</c> property of the JSON value, 0 when the value has none.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Increases with every write; overwriting requires the same revision (<c>If-Match</c>).</summary>
    public int Revision { get; set; }

    public required string Value { get; set; }

    public DateTime Created { get; set; }

    public DateTime Updated { get; set; }

    /// <summary>Soft delete; neither the API nor MCP tools see deleted documents.</summary>
    public DateTime? Deleted { get; set; }
}
