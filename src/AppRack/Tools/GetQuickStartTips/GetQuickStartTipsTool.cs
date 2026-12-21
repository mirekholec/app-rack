using System.ComponentModel;
using ModelContextProtocol.Server;

namespace AppRack.Tools.GetQuickStartTips;

[McpServerToolType]
public sealed class GetQuickStartTipsTool(GetQuickStartTipsQuery query)
{
    [McpServerTool(
        Name = "get-quick-start-tips",
        Title = "Quick start tips",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false,
        UseStructuredContent = true)]
    [ToolExample("All tips", "{}", """
        {
          "tips": [
            {
              "id": "6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44",
              "title": "Every app is a folder",
              "description": "Create wwwroot/{name}/index.html and the app is live at /{name}/."
            },
            {
              "id": "0b2d7c1a-5e3f-4a8b-9c6d-1e2f3a4b5c6d",
              "title": "Describe, do not code",
              "description": "Tell your AI agent what the app should do; it adds the page, the data type and the MCP tool."
            }
          ]
        }
        """)]
    [ToolExample("No tips yet", "{}", """{ "tips": [] }""")]
    [Description("Returns all tips from the App Rack Start app, each with a title and a description, in the order the user arranged them. Use it when the user asks how to work with App Rack or wants to see their quick start tips.")]
    public Task<QuickStartTips> GetQuickStartTips(CancellationToken cancellationToken = default) =>
        query.ExecuteAsync(cancellationToken);
}
