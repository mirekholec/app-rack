using System.Net;
using System.Net.Http.Json;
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
}
