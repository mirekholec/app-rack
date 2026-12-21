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

        var response = await admin.PostAsJsonAsync("/api/users", new { username = "  Jane ", password = "jane-password" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("jane", (await response.Content.ReadFromJsonAsync<UserResponse>())!.Username);
        await factory.SignInAsync("jane", "jane-password");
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
    [InlineData("jane doe", "jane-password", HttpStatusCode.BadRequest)]
    [InlineData("jane", "short", HttpStatusCode.BadRequest)]
    [InlineData("admin", "admin-password", HttpStatusCode.Conflict)]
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

        (await admin.PutAsJsonAsync($"/api/users/{adminId}/password", new { password = "new-admin-password" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("admin", "new-admin-password");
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
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "jane-password" })).EnsureSuccessStatusCode();
        var jane = await factory.SignInAsync("jane", "jane-password");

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
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "jane-password" })).EnsureSuccessStatusCode();
        var janeId = (await factory.GetUserAsync("jane")).Id;

        (await admin.PutAsJsonAsync($"/api/users/{janeId}/password", new { password = "reset-by-admin" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("jane", "reset-by-admin");
    }

    [Fact]
    public async Task OtherUsersManageOnlyTheirOwnPassword()
    {
        await using var factory = new AppRackFactory();
        var admin = await factory.SignInAsync();
        (await admin.PostAsJsonAsync("/api/users", new { username = "jane", password = "jane-password" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/users", new { username = "joe", password = "joe-password" })).EnsureSuccessStatusCode();
        var jane = await factory.SignInAsync("jane", "jane-password");
        var adminId = (await factory.GetUserAsync()).Id;
        var janeId = (await factory.GetUserAsync("jane")).Id;
        var joeId = (await factory.GetUserAsync("joe")).Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PutAsJsonAsync($"/api/users/{adminId}/password", new { password = "taken-over" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PutAsJsonAsync($"/api/users/{joeId}/password", new { password = "taken-over" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.PostAsJsonAsync("/api/users", new { username = "eve", password = "eve-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await jane.DeleteAsync($"/api/users/{adminId}")).StatusCode);
        (await jane.PutAsJsonAsync($"/api/users/{janeId}/password", new { password = "new-jane-password" })).EnsureSuccessStatusCode();

        await factory.SignInAsync("admin");
        await factory.SignInAsync("jane", "new-jane-password");
    }
}
