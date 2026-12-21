using AppRack.Apps;

namespace AppRack.Tools.GetQuickStartTips;

/// <summary>The document quickstart/tips/default as the Start app writes it (Apps/Schemas/quickstart/tips.schema.json).</summary>
[AppDataSchema("quickstart", "tips", Version = 1)]
public sealed class StoredQuickStartTips
{
    public required int Version { get; init; }

    public required List<StoredQuickStartTip> Tips { get; init; }
}

public sealed class StoredQuickStartTip
{
    public required Guid Id { get; init; }

    public required string Title { get; init; }

    public required string Description { get; init; }
}
