using System.Net.Http.Headers;
using System.Text.Json;
using AppRack.Data;
using AppRack.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AppRack.Tests;

/// <summary>A new database starts with the initial documents; an existing one never gets them again.</summary>
public sealed class InitialDataTests
{
    private const string Url = "/api/data/quickstart/tips/default";

    private static readonly InitialData Tips = InitialData.Parse("""
        [
          {
            "app": "quickstart",
            "type": "tips",
            "key": "default",
            "date": null,
            "value": { "version": 1, "tips": [{ "id": "6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44", "title": "Seeded", "description": "" }] }
          }
        ]
        """);

    [Fact]
    public async Task NewDatabaseStartsWithInitialDocumentsAndTheFirstUser()
    {
        await using var factory = new AppRackFactory(Tips);
        var browser = await factory.SignInAsync();

        var loaded = JsonDocument.Parse(await browser.GetStringAsync(Url)).RootElement;
        Assert.Equal(1, loaded.GetProperty("revision").GetInt32());
        Assert.Equal(1, loaded.GetProperty("version").GetInt32());
        Assert.Equal("Seeded", loaded.GetProperty("value").GetProperty("tips")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task LaterStartsKeepTheUsersChanges()
    {
        await using var factory = new AppRackFactory(Tips);
        var browser = await factory.SignInAsync();
        var put = new HttpRequestMessage(HttpMethod.Put, Url)
        {
            Content = new StringContent("""{"version":1,"tips":[]}""", MediaTypeHeaderValue.Parse("application/json"))
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"1\""));
        (await browser.SendAsync(put)).EnsureSuccessStatusCode();

        // Every start runs the migrations, and with them the seeding.
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        }

        var loaded = JsonDocument.Parse(await browser.GetStringAsync(Url)).RootElement;
        Assert.Equal(2, loaded.GetProperty("revision").GetInt32());
        Assert.Equal(0, loaded.GetProperty("value").GetProperty("tips").GetArrayLength());
    }

    [Fact]
    public async Task DatabaseWithUsersIsNeverSeeded()
    {
        await using var factory = new AppRackFactory();
        await factory.SignInAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await Tips.SeedAsync(db, TimeProvider.System, CancellationToken.None);

        Assert.False(await db.AppData.AnyAsync());
    }

    [Fact]
    public async Task ExportWritesTheLiveDocuments()
    {
        await using var factory = new AppRackFactory(Tips);
        await factory.SaveDocumentAsync("launcher", "layout", "default", """{"version":1,"cells":{"users":0}}""");

        using var scope = factory.Services.CreateScope();
        var exported = InitialData.Parse(await InitialData.ExportAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>()));

        Assert.Equal(["launcher/layout/default", "quickstart/tips/default"], exported.Documents.Select(document => $"{document.App}/{document.Type}/{document.Key}"));
        Assert.Equal(0, exported.Documents[0].Value.GetProperty("cells").GetProperty("users").GetInt32());
    }
}
