using System.Net;
using System.Net.Http.Json;
using AppRack.Auth;
using AppRack.Tests.Infrastructure;
using AppRack.Users;

namespace AppRack.Tests;

/// <summary>A sign-in with a weak password (such as the first admin / admin) requires a new password first.</summary>
public sealed class PasswordChangeTests
{
    private const string NewPassword = "Brand-New-Pass-7";

    [Fact]
    public async Task FirstSignInWithDefaultPasswordLeadsToNewPasswordPage()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();

        var response = await SignInWithDefaultPasswordAsync(browser, "/docs");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login/password/?returnUrl=%2Fdocs", response.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/login/password/")).StatusCode);
    }

    [Fact]
    public async Task AppsAndApiAreClosedUntilTheNewPasswordIsSet()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();
        await SignInWithDefaultPasswordAsync(browser, "/");

        foreach (var path in new[] { "/api/me", "/api/users", "/api/data/quickstart/tips/default" })
        {
            var response = await browser.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.True(response.Headers.Contains(AuthSetup.PasswordChangeHeader), $"{path} has no {AuthSetup.PasswordChangeHeader} header.");
        }

        var docs = await browser.GetAsync("/docs");
        Assert.Equal("/login/password/?returnUrl=%2Fdocs", docs.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task NewPasswordOpensTheAppsAndReplacesTheOldOne()
    {
        await using var factory = new AppRackFactory();
        var browser = factory.CreateBrowser();
        await SignInWithDefaultPasswordAsync(browser, "/");

        var weak = await browser.PostAsJsonAsync("/api/me/password", new { password = "admin" });
        var changed = await browser.PostAsJsonAsync("/api/me/password", new { password = NewPassword });

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal("admin", (await browser.GetFromJsonAsync<CurrentUser>("/api/me"))!.Username);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/docs")).StatusCode);
        Assert.Contains("error=1", (await SignInWithDefaultPasswordAsync(factory.CreateBrowser(), "/")).Headers.Location?.OriginalString);
        await factory.SignInAsync("admin", NewPassword);
    }

    [Fact]
    public async Task AnyUserWithAWeakPasswordMustChangeIt()
    {
        await using var factory = new AppRackFactory();
        var jane = await factory.AddUserWithOldPasswordAsync("jane", "jane-password");
        var browser = factory.CreateBrowser();

        var response = await browser.PostAsync("/login", AuthTests.Form(("username", jane.Username), ("password", "jane-password"), ("returnUrl", "/notes/")));

        Assert.Equal("/login/password/?returnUrl=%2Fnotes%2F", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task AnonymousUserCannotSetAPassword()
    {
        await using var factory = new AppRackFactory();

        var response = await factory.CreateBrowser().PostAsJsonAsync("/api/me/password", new { password = NewPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("admin", "Strong-Pass-123", true)]
    [InlineData("admin", "admin", false)]
    [InlineData("admin", "Short-Pass1", false)]
    [InlineData("admin", "only-lowercase-123", false)]
    [InlineData("admin", "ONLY-UPPERCASE-123", false)]
    [InlineData("admin", "No-Digits-Here", false)]
    [InlineData("admin", "My-Admin-Pass-1", false)]
    public void PasswordPolicyRequiresLengthMixAndNoUsername(string username, string password, bool valid)
    {
        Assert.Equal(valid, PasswordPolicy.Problem(username, password) is null);
    }

    private static Task<HttpResponseMessage> SignInWithDefaultPasswordAsync(HttpClient browser, string returnUrl) =>
        browser.PostAsync("/login", AuthTests.Form(
            ("username", AppRackSettings.DefaultAdminUsername),
            ("password", AppRackSettings.DefaultAdminPassword),
            ("returnUrl", returnUrl)));
}
