using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AppRack.Data;

/// <summary>
/// Documents a new database starts with, so a fresh copy of the repository shows the same content as the author's.
/// They live in <c>Data/Seed/app-data.json</c> (embedded in the assembly) and EF Core seeding writes them only into a
/// new database: one with no users and no documents yet. Users are never seeded; the first user comes from
/// <see cref="Users.UserStore"/>. Refresh the file from the local database with
/// <c>dotnet run --project src/AppRack -- export-seed</c>.
/// </summary>
public sealed class InitialData(IReadOnlyList<InitialDocument> documents)
{
    public const string ResourceName = "AppRack.Seed.app-data.json";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>No initial documents: every new database starts empty.</summary>
    public static InitialData None { get; } = new([]);

    public IReadOnlyList<InitialDocument> Documents => documents;

    public static InitialData Parse(string json) =>
        new(JsonSerializer.Deserialize<List<InitialDocument>>(json, JsonOptions) ?? []);

    public static InitialData FromAssembly()
    {
        using var stream = typeof(InitialData).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Initial data '{ResourceName}' is missing from the assembly.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Called by EF Core after <c>Migrate</c> and <c>dotnet ef database update</c>.</summary>
    public void Seed(DbContext context, TimeProvider time)
    {
        if (documents.Count == 0 || context.Set<User>().Any() || context.Set<AppDataItem>().Any())
        {
            return;
        }

        context.Set<AppDataItem>().AddRange(CreateItems(time));
        context.SaveChanges();
    }

    /// <summary>Called by EF Core after <c>MigrateAsync</c>, which runs at every start.</summary>
    public async Task SeedAsync(DbContext context, TimeProvider time, CancellationToken cancellationToken)
    {
        if (documents.Count == 0
            || await context.Set<User>().AnyAsync(cancellationToken)
            || await context.Set<AppDataItem>().AnyAsync(cancellationToken))
        {
            return;
        }

        context.Set<AppDataItem>().AddRange(CreateItems(time));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The live documents of a database, in the form of <c>Data/Seed/app-data.json</c>.</summary>
    public static async Task<string> ExportAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        var items = await db.AppData
            .Where(item => item.Deleted == null)
            .OrderBy(item => item.App).ThenBy(item => item.Type).ThenBy(item => item.Key)
            .ToListAsync(cancellationToken);
        var exported = items
            .Select(item => new InitialDocument(item.App, item.Type, item.Key, item.Date, JsonDocument.Parse(item.Value).RootElement.Clone()))
            .ToList();
        return JsonSerializer.Serialize(exported, JsonOptions) + Environment.NewLine;
    }

    private IEnumerable<AppDataItem> CreateItems(TimeProvider time)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return documents.Select(document => new AppDataItem
        {
            Id = Guid.NewGuid(),
            App = document.App,
            Type = document.Type,
            Key = document.Key,
            Date = document.Date,
            SchemaVersion = document.Value.TryGetProperty("version", out var version)
                && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out var number) ? number : 0,
            Revision = 1,
            Value = JsonSerializer.Serialize(document.Value),
            Created = now,
            Updated = now
        });
    }
}

/// <summary>One document of <c>Data/Seed/app-data.json</c>: its address, date and JSON value.</summary>
public sealed record InitialDocument(string App, string Type, string Key, DateOnly? Date, JsonElement Value);
