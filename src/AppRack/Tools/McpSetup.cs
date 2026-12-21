using System.Reflection;
using AppRack.Auth;
using AppRack.Documentation;
using AppRack.Tools.Errors;
using AppRack.Tools.GetQuickStartTips;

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
                    Description = "Quick start tips"
                };
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorFilter.Create))
            .WithTools<GetQuickStartTipsTool>();

        services.AddSingleton<DocsPage>();
        return services;
    }

    public static IEndpointRouteBuilder MapAppRackMcp(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMcp("/mcp").RequireAuthorization(AuthSetup.McpPolicy);
        return endpoints;
    }
}
