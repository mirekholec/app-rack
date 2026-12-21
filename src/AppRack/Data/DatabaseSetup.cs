using AppRack.Users;
using Microsoft.EntityFrameworkCore;

namespace AppRack.Data;

public static class DatabaseSetup
{
    public static IServiceCollection AddAppRackDatabase(this IServiceCollection services, AppRackSettings settings)
    {
        services.AddSingleton(_ => InitialData.FromAssembly());
        services.AddDbContext<AppDbContext>((provider, options) => options
            .UseSqlite($"Data Source={settings.DatabasePath}")
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            // Runs after every migration run; InitialData writes only into a new database.
            .UseSeeding((context, _) => provider.GetRequiredService<InitialData>()
                .Seed(context, provider.GetRequiredService<TimeProvider>()))
            .UseAsyncSeeding((context, _, cancellationToken) => provider.GetRequiredService<InitialData>()
                .SeedAsync(context, provider.GetRequiredService<TimeProvider>(), cancellationToken)));

        // A copy of app.db in {APP_DATA_DIR}/backup at least once every 24 hours.
        services.AddSingleton<DatabaseBackup>();
        services.AddHostedService<DatabaseBackupService>();
        return services;
    }

    /// <summary>
    /// <c>dotnet run --project src/AppRack -- export-seed</c>: saves the documents of the local database (APP_DATA_DIR)
    /// as the initial data of new databases (Data/Seed/app-data.json). Reads the database, never changes it.
    /// </summary>
    public static async Task ExportInitialDataAsync(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<AppRackSettings>();
        if (!File.Exists(settings.DatabasePath))
        {
            Console.Error.WriteLine($"No database at {settings.DatabasePath}.");
            Environment.ExitCode = 1;
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var path = Path.Combine(app.Environment.ContentRootPath, "Data", "Seed", "app-data.json");
        await File.WriteAllTextAsync(path, await InitialData.ExportAsync(db));
        Console.WriteLine($"Saved the documents of {settings.DatabasePath} to {path}.");
    }

    /// <summary>Creates or upgrades the database schema and adds the first user to an empty database.</summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        var userStore = scope.ServiceProvider.GetRequiredService<UserStore>();
        await userStore.EnsureFirstUserAsync();
    }
}
