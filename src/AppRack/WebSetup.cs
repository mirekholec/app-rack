using Microsoft.AspNetCore.StaticFiles;

namespace AppRack;

public static class WebSetup
{
    /// <summary>
    /// Browsers send Origin with writes. A write from another site is refused, so a foreign page cannot post to
    /// /login, /logout or /api. OAuth and MCP endpoints are called by MCP clients and stay open.
    /// </summary>
    public static IApplicationBuilder UseSameOriginWrites(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            var isWrite = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method);
            var isOpen = request.Path.StartsWithSegments("/mcp") || request.Path.StartsWithSegments("/token") || request.Path.StartsWithSegments("/register");
            if (isWrite && !isOpen && request.Headers.Origin.ToString() is { Length: > 0 } origin
                && !(Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

    /// <summary>
    /// Serves wwwroot: / is the launcher, /{app}/ a mini app. Static files are public; data is protected by /api.
    /// Browsers always revalidate files (no build step, no version hashes), and .md notes are never served.
    /// </summary>
    public static IApplicationBuilder UseAppRackStaticFiles(this IApplicationBuilder app)
    {
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings.Remove(".md");
        return app.UseFileServer(new FileServerOptions
        {
            EnableDefaultFiles = true,
            StaticFileOptions =
            {
                ContentTypeProvider = contentTypes,
                OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "no-cache"
            }
        });
    }
}
