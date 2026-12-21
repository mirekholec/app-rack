using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AppRack.Tests.Infrastructure;

namespace AppRack.Tests;

public sealed class AppDataApiTests
{
    private const string Url = "/api/data/quickstart/tips/default";

    [Fact]
    public async Task SaveLoadAndDeleteWithRevisions()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();

        var created = await Put(browser, Url, """{"version":1,"tips":[]}""");
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal("\"1\"", created.Headers.ETag?.Tag);

        var updated = await Put(browser, Url, """{"version":1,"tips":[{"id":"6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44","title":"A","description":""}]}""", revision: 1);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var loaded = JsonDocument.Parse(await browser.GetStringAsync(Url)).RootElement;
        Assert.Equal(2, loaded.GetProperty("revision").GetInt32());
        Assert.Equal(1, loaded.GetProperty("version").GetInt32());
        Assert.Equal("A", loaded.GetProperty("value").GetProperty("tips")[0].GetProperty("title").GetString());

        var delete = new HttpRequestMessage(HttpMethod.Delete, Url);
        delete.Headers.IfMatch.Add(new EntityTagHeaderValue("\"2\""));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(delete)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task StaleRevisionIsAConflict()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        await Put(browser, Url, """{"version":1,"tips":[]}""");
        await Put(browser, Url, """{"version":1,"tips":[]}""", revision: 1);

        // Another window still has revision 1, and a page that never loaded the document sends none.
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(browser, Url, """{"version":1,"tips":[]}""", revision: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(browser, Url, """{"version":1,"tips":[]}""")).StatusCode);
    }

    [Theory]
    [InlineData("/api/data/unknown/tips/default", "{}")]
    [InlineData("/api/data/quickstart/tips/other-key", "{}")]
    [InlineData(Url, "[1, 2]")]
    [InlineData(Url, "not json")]
    public async Task InvalidRequestsAreRejected(string url, string body)
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(browser, url, body)).StatusCode);
    }

    [Theory]
    [InlineData("""{"tips":[]}""", "version")]
    [InlineData("""{"version":2,"tips":[]}""", "/version")]
    [InlineData("""{"version":1,"tips":[{"id":"not-a-uuid","title":"A","description":""}]}""", "/tips/0/id")]
    [InlineData("""{"version":1,"tips":[{"id":"6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44","title":"","description":""}]}""", "/tips/0/title")]
    [InlineData("""{"version":1,"tips":[],"extra":true}""", "extra")]
    public async Task DocumentsThatDoNotMatchTheSchemaAreNotStored(string body, string expected)
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();

        var response = await Put(browser, Url, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Contains("does not match the format of quickstart/tips", error.GetProperty("message").GetString());
        Assert.Contains(error.GetProperty("errors").EnumerateArray(), item => item.GetString()!.Contains(expected));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task DocumentsFromBeforeTheSchemaCanStillBeDeletedAndReplaced()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        await Put(browser, Url, """{"version":1,"tips":[]}""");
        await factory.OverwriteStoredDocumentAsync("quickstart", "tips", "default", """{"version":1,"tips":[{"title":"Old"}]}""");

        Assert.Equal(HttpStatusCode.OK, (await Put(browser, Url, """{"version":1,"tips":[]}""", revision: 1)).StatusCode);

        await factory.OverwriteStoredDocumentAsync("quickstart", "tips", "default", """{"version":1,"tips":[{"title":"Old"}]}""");
        var delete = new HttpRequestMessage(HttpMethod.Delete, Url);
        delete.Headers.IfMatch.Add(new EntityTagHeaderValue("\"2\""));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(delete)).StatusCode);
    }

    private static Task<HttpResponseMessage> Put(HttpClient browser, string url, string json, int? revision = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = new StringContent(json, MediaTypeHeaderValue.Parse("application/json")) };
        if (revision is { } value)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{value}\""));
        }

        return browser.SendAsync(request);
    }
}
