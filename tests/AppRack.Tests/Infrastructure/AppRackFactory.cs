using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AppRack.Auth;
using AppRack.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;

namespace AppRack.Tests.Infrastructure;

/// <summary>
/// The whole app with its own database in a temporary folder. The database starts empty unless
/// <paramref name="initialData"/> gives it documents (the real app uses Data/Seed/app-data.json).
/// </summary>
public sealed class AppRackFactory(InitialData? initialData = null) : WebApplicationFactory<Program>
{
    public const string Origin = "http://localhost";
    public const string AdminPassword = AppRackSettings.DefaultAdminPassword;

    private readonly string dataDirectory = Path.Combine(Path.GetTempPath(), "app-rack-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("APP_DATA_DIR", dataDirectory);
        builder.ConfigureTestServices(services => services.AddSingleton(initialData ?? InitialData.None));
    }

    /// <summary>A browser-like client: keeps cookies and does not follow redirects.</summary>
    public HttpClient CreateBrowser() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>A browser signed in as <paramref name="username"/>.</summary>
    public async Task<HttpClient> SignInAsync(string username = "admin", string password = AdminPassword)
    {
        var browser = CreateBrowser();
        var response = await browser.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = password,
            ["returnUrl"] = "/"
        }));
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        return browser;
    }

    public async Task<User> GetUserAsync(string username = "admin")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Users.SingleAsync(user => user.Username == username);
    }

    /// <summary>An MCP client talking to the real /mcp endpoint with a token of the admin user.</summary>
    public async Task<McpClient> ConnectMcpAsync()
    {
        var token = Services.GetRequiredService<TokenService>().Issue(await GetUserAsync(), Origin, "tests");
        var http = CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        return await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions { Endpoint = new Uri($"{Origin}/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
                http,
                ownsHttpClient: true));
    }

    /// <summary>Writes a document through the API, as a mini app would.</summary>
    public async Task SaveDocumentAsync(string app, string type, string key, string json)
    {
        using var browser = await SignInAsync();
        var response = await browser.PutAsync($"/api/data/{app}/{type}/{key}", new StringContent(json, MediaTypeHeaderValue.Parse("application/json")));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Replaces the value of a stored document directly in the database, past the schema check: data written before the
    /// schema changed, or by an older version of the app.
    /// </summary>
    public async Task OverwriteStoredDocumentAsync(string app, string type, string key, string json)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var version = JsonDocument.Parse(json).RootElement.TryGetProperty("version", out var property) ? property.GetInt32() : 0;
        var changed = await db.AppData
            .Where(item => item.App == app && item.Type == type && item.Key == key)
            .ExecuteUpdateAsync(item => item.SetProperty(i => i.Value, json).SetProperty(i => i.SchemaVersion, version));
        Assert.Equal(1, changed);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(dataDirectory))
        {
            Directory.Delete(dataDirectory, recursive: true);
        }
    }
}
