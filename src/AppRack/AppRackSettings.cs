namespace AppRack;

/// <summary>
/// Everything App Rack reads from environment variables. See .env.example for the full list.
/// </summary>
public sealed class AppRackSettings
{
    /// <summary>The first user, created in an empty database. The first sign-in asks for a new password.</summary>
    public const string DefaultAdminUsername = "admin";
    public const string DefaultAdminPassword = "admin";

    /// <summary>
    /// Folder with app.db, the token signing key and the cookie encryption keys (APP_DATA_DIR). Default: the data
    /// folder in the repository root during development, otherwise a data folder next to the app.
    /// </summary>
    public required string DataDirectory { get; init; }

    /// <summary>Public address such as https://apps.example.com (APP_PUBLIC_URL). Empty: taken from each request.</summary>
    public string? PublicUrl { get; init; }

    public string DatabasePath => Path.Combine(DataDirectory, "app.db");

    public static AppRackSettings FromConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        var defaultDirectory = environment.IsDevelopment()
            ? Path.Combine(environment.ContentRootPath, "..", "..", "data")
            : Path.Combine(environment.ContentRootPath, "data");
        var dataDirectory = Path.GetFullPath(configuration["APP_DATA_DIR"] is { Length: > 0 } dir ? dir : defaultDirectory);
        Directory.CreateDirectory(dataDirectory);

        return new AppRackSettings
        {
            DataDirectory = dataDirectory,
            PublicUrl = configuration["APP_PUBLIC_URL"] is { Length: > 0 } url ? url.TrimEnd('/') : null
        };
    }

    /// <summary>The address clients use to reach this server, e.g. https://apps.example.com.</summary>
    public string PublicOrigin(HttpRequest request) =>
        PublicUrl ?? $"{request.Scheme}://{request.Host}{request.PathBase}";
}
