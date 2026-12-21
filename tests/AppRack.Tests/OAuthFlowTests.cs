using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppRack.Tests.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;

namespace AppRack.Tests;

/// <summary>The OAuth flow an MCP client such as Claude goes through, from discovery to a call of /mcp.</summary>
public sealed class OAuthFlowTests
{
    private const string RedirectUri = "http://127.0.0.1:33418/callback";
    private const string Resource = $"{AppRackFactory.Origin}/mcp";

    [Fact]
    public async Task UserWithWeakPasswordSetsANewOneBeforeAllowingAClient()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();
        var clientId = await RegisterAsync(browser);
        var (_, challenge) = Pkce();
        await browser.PostAsync("/login", AuthTests.Form(("username", "admin"), ("password", AppRackSettings.DefaultAdminPassword), ("returnUrl", "/")));

        var consent = await browser.GetAsync(QueryHelpers.AddQueryString("/authorize", AuthorizeParameters(clientId, challenge)));
        var approved = await browser.PostAsync("/authorize", new FormUrlEncodedContent(
            AuthorizeParameters(clientId, challenge).Append(new("decision", "allow"))));

        Assert.StartsWith("/login/password/?returnUrl=%2Fauthorize", consent.Headers.Location?.OriginalString);
        Assert.StartsWith("/login/", approved.Headers.Location?.OriginalString);
        Assert.DoesNotContain("code=", approved.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ClientGetsTokenAfterUserAllowsIt()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();

        // 1. /mcp without a token points to the protected resource metadata.
        var anonymous = await factory.CreateClient().PostAsJsonAsync("/mcp", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Contains("/.well-known/oauth-protected-resource/mcp", anonymous.Headers.WwwAuthenticate.ToString());

        var metadata = JsonDocument.Parse(await browser.GetStringAsync("/.well-known/oauth-authorization-server")).RootElement;
        Assert.Equal($"{AppRackFactory.Origin}/register", metadata.GetProperty("registration_endpoint").GetString());

        // 2. Dynamic client registration.
        var clientId = await RegisterAsync(browser);

        // 3. /authorize sends an anonymous user to the login page and back.
        var (verifier, challenge) = Pkce();
        var authorizeUrl = QueryHelpers.AddQueryString("/authorize", AuthorizeParameters(clientId, challenge));
        var toLogin = await browser.GetAsync(authorizeUrl);
        Assert.StartsWith("/login/?returnUrl=%2Fauthorize", toLogin.Headers.Location?.OriginalString);

        browser = await factory.SignInAsync();
        var consent = await browser.GetAsync(authorizeUrl);
        Assert.Equal(HttpStatusCode.OK, consent.StatusCode);
        Assert.Contains("Test client", await consent.Content.ReadAsStringAsync());
        Assert.Equal("DENY", consent.Headers.GetValues("X-Frame-Options").Single());

        // 4. The user allows the client and it gets a code.
        var approved = await browser.PostAsync("/authorize", new FormUrlEncodedContent(
            AuthorizeParameters(clientId, challenge).Append(new("decision", "allow"))));
        var callback = QueryHelpers.ParseQuery(approved.Headers.Location!.Query);
        Assert.StartsWith(RedirectUri, approved.Headers.Location.OriginalString);
        Assert.Equal("xyz", callback["state"]);

        // 5. Code + PKCE verifier = access token; the code works only once.
        var tokenRequest = TokenRequest(clientId, callback["code"]!, verifier);
        var token = await factory.CreateClient().PostAsync("/token", new FormUrlEncodedContent(tokenRequest));
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        var accessToken = JsonDocument.Parse(await token.Content.ReadAsStringAsync()).RootElement.GetProperty("access_token").GetString();
        var reused = await factory.CreateClient().PostAsync("/token", new FormUrlEncodedContent(tokenRequest));
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);

        // 6. The token opens /mcp.
        var mcp = factory.CreateClient();
        mcp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        mcp.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        mcp.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
        var initialize = await mcp.PostAsJsonAsync("/mcp", new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "initialize",
            @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1.0" } }
        });
        Assert.Equal(HttpStatusCode.OK, initialize.StatusCode);
    }

    [Fact]
    public async Task DeniedClientGetsAnError()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        var clientId = await RegisterAsync(browser);
        var (_, challenge) = Pkce();

        var denied = await browser.PostAsync("/authorize", new FormUrlEncodedContent(
            AuthorizeParameters(clientId, challenge).Append(new("decision", "deny"))));

        Assert.Equal("access_denied", QueryHelpers.ParseQuery(denied.Headers.Location!.Query)["error"]);
    }

    [Fact]
    public async Task WrongVerifierGetsNoToken()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        var clientId = await RegisterAsync(browser);
        var (_, challenge) = Pkce();
        var approved = await browser.PostAsync("/authorize", new FormUrlEncodedContent(
            AuthorizeParameters(clientId, challenge).Append(new("decision", "allow"))));
        string code = QueryHelpers.ParseQuery(approved.Headers.Location!.Query)["code"].Single()!;

        var token = await factory.CreateClient().PostAsync("/token", new FormUrlEncodedContent(TokenRequest(clientId, code, "wrong-verifier")));

        Assert.Equal(HttpStatusCode.BadRequest, token.StatusCode);
    }

    [Fact]
    public async Task UnregisteredRedirectUriIsRejected()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        var clientId = await RegisterAsync(browser);
        var (_, challenge) = Pkce();
        var parameters = AuthorizeParameters(clientId, challenge)
            .Select(pair => pair.Key == "redirect_uri" ? new KeyValuePair<string, string?>("redirect_uri", "https://evil.example/callback") : pair);

        var response = await browser.GetAsync(QueryHelpers.AddQueryString("/authorize", parameters));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<string> RegisterAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/register", new
        {
            client_name = "Test client",
            redirect_uris = new[] { RedirectUri },
            token_endpoint_auth_method = "none"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("client_id").GetString()!;
    }

    private static IEnumerable<KeyValuePair<string, string?>> AuthorizeParameters(string clientId, string challenge) =>
        new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = "xyz",
            ["resource"] = Resource,
            ["scope"] = "mcp"
        };

    private static Dictionary<string, string> TokenRequest(string clientId, string code, string verifier) => new()
    {
        ["grant_type"] = "authorization_code",
        ["client_id"] = clientId,
        ["code"] = code,
        ["redirect_uri"] = RedirectUri,
        ["code_verifier"] = verifier,
        ["resource"] = Resource
    };

    private static (string Verifier, string Challenge) Pkce()
    {
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (verifier, WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }
}
