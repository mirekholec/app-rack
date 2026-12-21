using System.ComponentModel;

namespace AppRack.Tools.GetQuickStartTips;

/// <summary>Output of get-quick-start-tips.</summary>
public sealed record QuickStartTips(
    [property: Description("Tips in the order the user arranged them in the Start app.")] IReadOnlyList<QuickStartTip> Tips);

public sealed record QuickStartTip(
    Guid Id,
    string Title,
    [property: Description("Plain text, may contain line breaks.")] string Description);
