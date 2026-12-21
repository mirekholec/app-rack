using AppRack;
using AppRack.Apps;
using AppRack.Auth;
using AppRack.Data;
using AppRack.Documentation;
using AppRack.Tools;
using AppRack.Users;

var builder = WebApplication.CreateBuilder(args);

// All configuration comes from environment variables, see .env.example.
var settings = AppRackSettings.FromConfiguration(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(settings);
builder.Services.AddAppRackDatabase(settings);
builder.Services.AddAppRackAuthentication(settings);
builder.Services.AddAppRackMcp();
builder.Services.AddHealthChecks();

var app = builder.Build();

// dotnet run --project src/AppRack -- export-seed: the local documents become the initial data of new databases.
if (args is ["export-seed"])
{
    await app.ExportInitialDataAsync();
    return;
}

// Creates or upgrades data/app.db, fills a new one with Data/Seed/app-data.json and adds the first user.
await app.PrepareDatabaseAsync();

app.UseSameOriginWrites();
app.UseAppRackStaticFiles();
app.UseRouting();          // after static files, so /login/ serves the page and POST /login signs in
app.UseAuthentication();
app.UseAuthorization();

app.MapLogin();          // POST /login, POST /logout, GET /api/me
app.MapUsers();          // /api/users
app.MapAppData();        // /api/data/{app}/{type}/{key}
app.MapOAuth();          // /.well-known/..., /register, /authorize, /token
app.MapAppRackMcp();     // /mcp
app.MapDocs();           // /docs
app.MapHealthChecks("/health");

app.Run();

// Lets integration tests start the app with WebApplicationFactory.
public partial class Program;
