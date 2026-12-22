using System.Reflection;
using AppRack.Auth;
using AppRack.Documentation;
using AppRack.Tools.Errors;
using AppRack.Tools.GetQuickStartTips;
using ModelContextProtocol.Extensions.Skills;

// The Skills extension is experimental in the SDK (MCPEXP005); App Rack uses it on purpose as a demo.
#pragma warning disable MCPEXP005

namespace AppRack.Tools;

/// <summary>
/// The MCP server on /mcp. Every tool lives in its own folder under Tools/ (Tool + Query or Command + models)
/// and is registered here.
/// </summary>
public static class McpSetup
{
    /// <summary>Server version from &lt;Version&gt; in AppRack.csproj.</summary>
    public static readonly string ServerVersion = typeof(McpSetup).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
        .InformationalVersion;

    /// <summary>Agent Skills served over MCP, copied next to the app from src/AppRack/Skills.</summary>
    public static readonly string SkillsDirectory = Path.Combine(AppContext.BaseDirectory, "Skills");

    public static IServiceCollection AddAppRackMcp(this IServiceCollection services)
    {
        // Queries read data, Commands change it; tools only call them.
        services.AddScoped<GetQuickStartTipsQuery>();

        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = "app-rack",
                    Title = "App Rack",
                    Version = ServerVersion,
                    // Sent with every response, so keep it a short list of what the tools cover.
                    Description = "Quick start tips, quick start checklist skill"
                };
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorFilter.Create))
            .WithTools<GetQuickStartTipsTool>()
            // Demo of the MCP Skills extension (SEP-2640): every folder in Skills/ with a SKILL.md is one skill,
            // listed by skills/list and skills/get, and each of its files is a skill:// resource.
            .WithSkillsFromSubdirectories(SkillsDirectory);

        services.AddSingleton<DocsPage>();
        return services;
    }

    public static IEndpointRouteBuilder MapAppRackMcp(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMcp("/mcp").RequireAuthorization(AuthSetup.McpPolicy);
        return endpoints;
    }
}
