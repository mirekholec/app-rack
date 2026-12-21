using System.Net;
using System.Net.Http.Json;
using AppRack.Auth;
using AppRack.Tests.Infrastructure;
using AppRack.Users;

namespace AppRack.Tests;

public sealed class UsersApiTests
{
    [Fact]
    public async Task AddUserWhoCanSignIn()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();

        var response = await admin.PostAsJsonAsync("/api/users", new { username = "  Jane ", password = "Secret-Pass-42" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("jane", (await response.Content.ReadFromJsonAsync<UserResponse>())!.Username);
        await factory.SignInAsync("jane", "Secret-Pass-42");
    }

    [Fact]
    public async Task ListNeverContainsPasswordHashes()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();

        var json = await admin.GetStringAsync("/api/users");

        Assert.Contains("\"username\":\"admin\"", json);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("jane doe", "Secret-Pass-42", HttpStatusCode.BadRequest)]
    [InlineData("jane", "short", HttpStatusCode.BadRequest)]
    [InlineData("jane", "jane-password", HttpStatusCode.BadRequest)]
    [InlineData("admin", "Strong-Pass-123", HttpStatusCode.Conflict)]
    public async Task InvalidUsersAreRejected(string username, string password, HttpStatusCode expected)
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();

        var response = await admin.PostAsJsonAsync("/api/users", new { username, password });

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task ChangedPasswordWorksForTheNextSignIn()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        var adminId = (await factory.GetUserAsync()).Id;

        (await admin.PutAsJsonAsync($"/api/users/{adminId}/password", new { password = "New-Secret-42x" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("admin", "New-Secret-42x");
    }

    [Fact]
    public async Task UserCannotDeleteThemselves()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        var adminId = (await factory.GetUserAsync()).Id;

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync($"/api/users/{adminId}")).StatusCode);
    }

    [Fact]
    public async Task FirstUserIsTheAdmin()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "Secret-Pass-42" })).EnsureSuccessStatusCode();
        var jane = await factory.SignInAsync("jane", "Secret-Pass-42");

        Assert.True((await admin.GetFromJsonAsync<CurrentUser>("/api/me"))!.IsAdmin);
        Assert.False((await jane.GetFromJsonAsync<CurrentUser>("/api/me"))!.IsAdmin);
        var users = (await jane.GetFromJsonAsync<UserListResponse>("/api/users"))!.Items;
        Assert.Equal("admin", Assert.Single(users, user => user.IsAdmin).Username);
    }

    [Fact]
    public async Task AdminChangesPasswordOfAnotherUser()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "Secret-Pass-42" })).EnsureSuccessStatusCode();
        var janeId = (await factory.GetUserAsync("jane")).Id;

        (await admin.PutAsJsonAsync($"/api/users/{janeId}/password", new { password = "Reset-Pass-42" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("jane", "Reset-Pass-42");
    }

    [Fact]
    public async Task OtherUsersManageOnlyTheirOwnPassword()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "Secret-Pass-42" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/users", new { username = "joe", password = "Other-Pass-42" })).EnsureSuccessStatusCode();
        var jane = await factory.SignInAsync("jane", "Secret-Pass-42");
        var adminId = (await factory.GetUserAsync()).Id;
        var janeId = (await factory.GetUserAsync("jane")).Id;
        var joeId = (await factory.GetUserAsync("joe")).Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PutAsJsonAsync($"/api/users/{adminId}/password", new { password = "taken-over" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PutAsJsonAsync($"/api/users/{joeId}/password", new { password = "taken-over" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PostAsJsonAsync("/api/users", new { username = "eve", password = "eve-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.DeleteAsync($"/api/users/{adminId}")).StatusCode);
        (await jane.PutAsJsonAsync($"/api/users/{janeId}/password", new { password = "New-Pass-4242" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("admin");
        await factory.SignInAsync("jane", "New-Pass-4242");
    }
}
