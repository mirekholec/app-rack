using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using AppRack.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace AppRack.Auth;

/// <summary>
/// A small OAuth 2.1 authorization server for MCP clients (Claude, VS Code, MCP Inspector...):
/// metadata discovery, dynamic client registration, authorization code with PKCE and token issuing.
/// The user approves a client on /authorize after signing in with the normal login page.
/// </summary>
public static class OAuthEndpoints
{
    public const string Scope = "mcp";

    public static string ResourceUrl(string origin) => $"{origin}/mcp";

    public static string ResourceMetadataUrl(string origin) => $"{origin}/.well-known/oauth-protected-resource/mcp";

    public static IEndpointRouteBuilder MapOAuth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/.well-known/oauth-protected-resource", ProtectedResourceMetadata);
        endpoints.MapGet("/.well-known/oauth-protected-resource/mcp", ProtectedResourceMetadata);
        endpoints.MapGet("/.well-known/oauth-authorization-server", AuthorizationServerMetadata);
        endpoints.MapPost("/register", RegisterAsync);
        endpoints.MapGet("/authorize", AuthorizeAsync);
        endpoints.MapPost("/authorize", ApproveAsync).DisableAntiforgery();
        endpoints.MapPost("/token", TokenAsync).DisableAntiforgery();
        return endpoints;
    }

    private static IResult ProtectedResourceMetadata(HttpRequest request, AppRackSettings settings)
    {
        var origin = settings.PublicOrigin(request);
        return Results.Json(new
        {
            resource = ResourceUrl(origin),
            authorization_servers = new[] { origin },
            bearer_methods_supported = new[] { "header" },
            scopes_supported = new[] { Scope }
        });
    }

    private static IResult AuthorizationServerMetadata(HttpRequest request, AppRackSettings settings)
    {
        var origin = settings.PublicOrigin(request);
        return Results.Json(new
        {
            issuer = origin,
            authorization_endpoint = $"{origin}/authorize",
            token_endpoint = $"{origin}/token",
            registration_endpoint = $"{origin}/register",
            response_types_supported = new[] { "code" },
            grant_types_supported = new[] { "authorization_code" },
            code_challenge_methods_supported = new[] { "S256" },
            token_endpoint_auth_methods_supported = OAuthClients.AuthMethods,
            scopes_supported = new[] { Scope }
        });
    }

    private static async Task<IResult> RegisterAsync(HttpRequest request, OAuthClients clients)
    {
        NoStore(request.HttpContext);
        ClientRegistrationRequest? registration;
        try
        {
            registration = await request.ReadFromJsonAsync<ClientRegistrationRequest>(request.HttpContext.RequestAborted);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException)
        {
            return Error("invalid_client_metadata");
        }

        // RFC 7591: a missing authentication method means client_secret_basic.
        var authMethod = registration?.TokenEndpointAuthMethod ?? "client_secret_basic";
        if (registration?.RedirectUris is not { Length: > 0 } redirectUris
            || !OAuthClients.AuthMethods.Contains(authMethod)
            || !redirectUris.All(IsAllowedRedirectUri))
        {
            return Error("invalid_client_metadata");
        }

        var name = registration.ClientName is { Length: > 0 } clientName ? clientName[..Math.Min(clientName.Length, 80)] : null;
        var (clientId, clientSecret) = clients.Register(new OAuthClient(name, redirectUris, authMethod));
        var response = new Dictionary<string, object?>
        {
            ["client_id"] = clientId,
            ["client_id_issued_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["client_name"] = name,
            ["redirect_uris"] = redirectUris,
            ["token_endpoint_auth_method"] = authMethod,
            ["grant_types"] = new[] { "authorization_code" },
            ["response_types"] = new[] { "code" }
        };
        if (clientSecret is not null)
        {
            response["client_secret"] = clientSecret;
            response["client_secret_expires_at"] = 0;
        }

        return Results.Json(response, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>Shows the approval page, or sends the user to the login page first.</summary>
    private static async Task<IResult> AuthorizeAsync(HttpContext context, AppRackSettings settings, OAuthClients clients)
    {
        var request = AuthorizationRequest.From(context.Request.Query);
        if (request.Validate(clients, settings.PublicOrigin(context.Request)) is not { } client)
        {
            return Results.BadRequest("Invalid authorization request.");
        }

        var login = await context.AuthenticateAsync(AuthSetup.CookieScheme);
        if (!login.Succeeded)
        {
            return Results.Redirect(LoginEndpoints.LoginUrl(context.Request.Path + context.Request.QueryString));
        }

        if (login.Principal!.MustChangePassword())
        {
            return Results.Redirect(LoginEndpoints.PasswordChangeUrl(context.Request.Path + context.Request.QueryString));
        }

        // The approval page must never be shown inside a frame of another site (clickjacking).
        context.Response.Headers.XFrameOptions = "DENY";
        context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";
        NoStore(context);
        return Results.Content(ConsentPage(request, client, login.Principal!.Identity!.Name!), "text/html; charset=utf-8");
    }

    /// <summary>The user pressed Allow or Deny. The cookie is sent only by pages of this site (SameSite=Lax).</summary>
    private static async Task<IResult> ApproveAsync(
        HttpContext context,
        AppRackSettings settings,
        OAuthClients clients,
        OAuthCodes codes)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var request = AuthorizationRequest.From(form);
        var origin = settings.PublicOrigin(context.Request);
        if (request.Validate(clients, origin) is null)
        {
            return Results.BadRequest("Invalid authorization request.");
        }

        var login = await context.AuthenticateAsync(AuthSetup.CookieScheme);
        if (!login.Succeeded || login.Principal!.MustChangePassword() || login.Principal.UserId() is not { } userId)
        {
            return Results.Redirect(LoginEndpoints.LoginUrl("/"));
        }

        var parameters = new Dictionary<string, string?> { ["state"] = request.State };
        if (form["decision"] == "allow")
        {
            parameters["code"] = codes.Create(request.ClientId!, request.RedirectUri!, request.CodeChallenge!, request.Resource ?? ResourceUrl(origin), userId);
        }
        else
        {
            parameters["error"] = "access_denied";
        }

        if (request.State is null)
        {
            parameters.Remove("state");
        }

        return Results.Redirect(QueryHelpers.AddQueryString(request.RedirectUri!, parameters));
    }

    private static async Task<IResult> TokenAsync(
        HttpContext context,
        AppRackSettings settings,
        OAuthClients clients,
        OAuthCodes codes,
        TokenService tokens,
        UserStore users,
        ILoggerFactory loggerFactory)
    {
        NoStore(context);
        var logger = loggerFactory.CreateLogger(typeof(OAuthEndpoints).FullName!);
        if (!context.Request.HasFormContentType)
        {
            return Error("invalid_request");
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (form["grant_type"] != "authorization_code")
        {
            return Error("unsupported_grant_type");
        }

        if (AuthenticateClient(context.Request, form, clients) is not { } clientId)
        {
            logger.LogWarning("Token request rejected: invalid_client.");
            return Error("invalid_client", StatusCodes.Status401Unauthorized);
        }

        var origin = settings.PublicOrigin(context.Request);
        var code = codes.Redeem(form["code"]);
        var resource = form["resource"].ToString() is { Length: > 0 } requested ? requested : ResourceUrl(origin);
        if (code is null
            || code.ClientId != clientId
            || code.RedirectUri != form["redirect_uri"]
            || code.Resource != resource
            || !VerifyPkce(form["code_verifier"].ToString(), code.CodeChallenge)
            || await users.FindAsync(code.UserId, context.RequestAborted) is not { } user)
        {
            logger.LogWarning("Token request rejected: invalid_grant.");
            return Error("invalid_grant");
        }

        var token = tokens.Issue(user, origin, clientId);
        logger.LogInformation("Issued an MCP access token for user {Username}.", user.Username);
        return Results.Json(new
        {
            access_token = token.Value,
            token_type = "Bearer",
            expires_in = token.ExpiresIn,
            scope = Scope
        });
    }

    // Client authentication at /token: public clients send only client_id, confidential ones a secret in the
    // form (client_secret_post) or in the Authorization header (client_secret_basic).
    private static string? AuthenticateClient(HttpRequest request, IFormCollection form, OAuthClients clients)
    {
        string? clientId = form["client_id"];
        string? secret = form["client_secret"];
        var method = form.ContainsKey("client_secret") ? "client_secret_post" : "none";

        if (request.Headers.Authorization.ToString() is { Length: > 0 } header)
        {
            if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) || form.ContainsKey("client_secret"))
            {
                return null;
            }

            try
            {
                var credentials = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..]));
                var separator = credentials.IndexOf(':');
                if (separator <= 0)
                {
                    return null;
                }

                clientId = Uri.UnescapeDataString(credentials[..separator]);
                secret = Uri.UnescapeDataString(credentials[(separator + 1)..]);
                method = "client_secret_basic";
            }
            catch (FormatException)
            {
                return null;
            }
        }

        var client = clients.Find(clientId);
        var valid = client is not null
            && client.AuthMethod == method
            && (method == "none" || clients.IsValidSecret(clientId!, secret));
        return valid ? clientId : null;
    }

    // Remote clients must use https; http is fine only for a client running on the same machine.
    private static bool IsAllowedRedirectUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.IsNullOrEmpty(uri.Fragment)
        && string.IsNullOrEmpty(uri.UserInfo)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    private static bool VerifyPkce(string verifier, string expectedChallenge)
    {
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(challenge), Encoding.ASCII.GetBytes(expectedChallenge));
    }

    private static IResult Error(string error, int statusCode = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error }, statusCode: statusCode);

    private static void NoStore(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
    }

    private static string ConsentPage(AuthorizationRequest request, OAuthClient client, string username)
    {
        var html = HtmlEncoder.Default;
        var clientName = html.Encode(client.Name ?? "An unnamed MCP client");
        var redirectHost = html.Encode(new Uri(request.RedirectUri!).Authority);
        var hiddenFields = string.Concat(request.Fields().Select(field =>
            $"""<input type="hidden" name="{field.Key}" value="{html.Encode(field.Value)}">"""));

        return $"""
            <!doctype html>
            <html lang="en">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <meta name="robots" content="noindex, nofollow">
                <title>Connect to App Rack</title>
                <link rel="icon" href="/favicon.svg" type="image/svg+xml">
                <link rel="stylesheet" href="/theme.css">
                <link rel="stylesheet" href="/login/login.css">
            </head>
            <body>
            <main class="card">
                <h1>Connect to App Rack</h1>
                <p><strong>{clientName}</strong> wants to use all App Rack MCP tools as <strong>{html.Encode(username)}</strong>.</p>
                <p class="hint">After you allow it, you will return to {redirectHost}.</p>
                <form method="post" action="/authorize" class="actions">
                    {hiddenFields}
                    <button type="submit" name="decision" value="deny" class="btn btn-secondary">Deny</button>
                    <button type="submit" name="decision" value="allow" class="btn">Allow</button>
                </form>
            </main>
            </body>
            </html>
            """;
    }

    private sealed class ClientRegistrationRequest
    {
        [JsonPropertyName("client_name")]
        public string? ClientName { get; init; }

        [JsonPropertyName("redirect_uris")]
        public string[]? RedirectUris { get; init; }

        [JsonPropertyName("token_endpoint_auth_method")]
        public string? TokenEndpointAuthMethod { get; init; }
    }

    /// <summary>Parameters of /authorize, read from the query (GET) or from the approval form (POST).</summary>
    private sealed record AuthorizationRequest(
        string? ResponseType,
        string? ClientId,
        string? RedirectUri,
        string? CodeChallenge,
        string? CodeChallengeMethod,
        string? State,
        string? Resource,
        string? Scope)
    {
        public static AuthorizationRequest From(IEnumerable<KeyValuePair<string, StringValues>> values)
        {
            var map = values.ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
            string? Get(string key) => map.TryGetValue(key, out var value) && value.Length > 0 ? value : null;
            return new AuthorizationRequest(
                Get("response_type"),
                Get("client_id"),
                Get("redirect_uri"),
                Get("code_challenge"),
                Get("code_challenge_method"),
                Get("state"),
                Get("resource"),
                Get("scope"));
        }

        /// <summary>The registered client when every parameter is valid, otherwise <c>null</c>.</summary>
        public OAuthClient? Validate(OAuthClients clients, string origin)
        {
            var client = clients.Find(ClientId);
            var valid = client is not null
                && ResponseType == "code"
                && CodeChallengeMethod == "S256"
                && CodeChallenge is not null
                && RedirectUri is not null
                && client.RedirectUris.Contains(RedirectUri)
                && (Resource ?? ResourceUrl(origin)) == ResourceUrl(origin);
            return valid ? client : null;
        }

        // Hidden fields of the approval form, so POST /authorize receives the same request.
        public IEnumerable<KeyValuePair<string, string>> Fields() =>
            new Dictionary<string, string?>
            {
                ["response_type"] = ResponseType,
                ["client_id"] = ClientId,
                ["redirect_uri"] = RedirectUri,
                ["code_challenge"] = CodeChallenge,
                ["code_challenge_method"] = CodeChallengeMethod,
                ["state"] = State,
                ["resource"] = Resource,
                ["scope"] = Scope
            }
            .Where(field => field.Value is not null)
            .Select(field => new KeyValuePair<string, string>(field.Key, field.Value!));
    }
}
