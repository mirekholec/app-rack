using System.Net;
using System.Net.Http.Json;
using AppRack.Auth;
using AppRack.Tests.Infrastructure;

namespace AppRack.Tests;

public sealed class AuthTests
{
    [Fact]
    public async Task ApiRequiresLogin()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/data/quickstart/tips/default")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task WrongPasswordReturnsToLoginWithError()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();

        var response = await browser.PostAsync("/login", Form(("username", "admin"), ("password", "wrong"), ("returnUrl", "/docs")));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login/?returnUrl=%2Fdocs&error=1", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task FirstUserIsAdminWithDefaultPassword()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();

        var me = await browser.GetFromJsonAsync<CurrentUser>("/api/me");

        Assert.Equal("admin", me!.Username);
    }

    [Fact]
    public async Task LoginReturnsOnlyToLocalPages()
    {
        await using var factory = new AppRackFactory();
        await factory.SetAdminPasswordAsync();
        var browser = factory.CreateBrowser();

        var response = await browser.PostAsync("/login", Form(("username", "admin"), ("password", AppRackFactory.AdminPassword), ("returnUrl", "//evil.example/")));

        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task DocsRedirectAnonymousUserToLogin()
    {
        await using var factory = new AppRackFactory();

        var anonymous = await factory.CreateBrowser().GetAsync("/docs");
        var signedIn = await (await factory.SignInAsync()).GetAsync("/docs");

        Assert.Equal("/login/?returnUrl=%2Fdocs", anonymous.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Contains("get-quick-start-tips", await signedIn.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WriteFromAnotherSiteIsRefused()
    {
        await using var factory = new AppRackFactory();
        var browser = await factory.SignInAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/logout");
        request.Headers.Add("Origin", "https://evil.example");

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task DeletedUserLosesAccessImmediately()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "Secret-Pass-42" })).EnsureSuccessStatusCode();
        var jane = await factory.SignInAsync("jane", "Secret-Pass-42");
        var janeId = (await factory.GetUserAsync("jane")).Id;

        (await admin.DeleteAsync($"/api/users/{janeId}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await jane.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task StaticPagesArePublicAndAlwaysRevalidated()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();

        foreach (var path in new[] { "/", "/login/", "/quickstart/", "/users/", "/theme.css", "/app-storage.js" })
        {
            var response = await browser.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task RememberMeKeepsTheSignInAfterTheBrowserCloses()
    {
        await using var factory = new AppRackFactory();
        await factory.SetAdminPasswordAsync();
        var browser = factory.CreateBrowser();

        var response = await browser.PostAsync("/login", Form(("username", "admin"), ("password", AppRackFactory.AdminPassword), ("returnUrl", "/"), ("remember", "true")));

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(AuthSetup.CookieName + "="));
        var expires = DateTimeOffset.Parse(cookie.Split(';').Select(part => part.Trim()).Single(part => part.StartsWith("expires=")).Split('=', 2)[1]);
        Assert.InRange(expires - DateTimeOffset.UtcNow, AuthSetup.CookieLifetime - TimeSpan.FromMinutes(5), AuthSetup.CookieLifetime);
    }

    [Fact]
    public async Task WithoutRememberMeTheSignInEndsWithTheBrowserSession()
    {
        await using var factory = new AppRackFactory();
        await factory.SetAdminPasswordAsync();
        var browser = factory.CreateBrowser();

        var response = await browser.PostAsync("/login", Form(("username", "admin"), ("password", AppRackFactory.AdminPassword), ("returnUrl", "/")));

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(AuthSetup.CookieName + "="));
        Assert.DoesNotContain("expires=", cookie);
        Assert.DoesNotContain("max-age=", cookie);
    }

    internal static FormUrlEncodedContent Form(params (string Name, string Value)[] fields) =>
        new(fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)));
}
