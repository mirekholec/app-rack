using System.Text.Json;
using AppRack.Apps;
using AppRack.Data;

namespace AppRack.Tests.Infrastructure;

/// <summary>The example document of every registered type (Apps/Schemas/{app}/{type}.example.json).</summary>
public static class Examples
{
    /// <summary>Key and date an example is stored under, by the key kind of its type.</summary>
    public static (string Key, DateOnly? Date) AddressOf(AppDataKeyKind kind) => kind switch
    {
        AppDataKeyKind.Singleton => (AppDataQueries.DefaultKey, null),
        AppDataKeyKind.Day => ("2026-01-15", new DateOnly(2026, 1, 15)),
        AppDataKeyKind.Month => ("2026-01", new DateOnly(2026, 1, 1)),
        AppDataKeyKind.Id => ("6a3f2c1e-8b4d-4e5f-9a1b-2c3d4e5f6a7b", new DateOnly(2026, 1, 15)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string PathOf(string app, string type) => Path.Combine(Repository.Schemas, app, $"{type}.example.json");

    public static string JsonOf(string app, string type) => File.ReadAllText(PathOf(app, type));

    /// <summary>A database that starts with the example of every type, as if the apps had written them.</summary>
    public static InitialData AsInitialData() => new([.. AppDataTypes.All.Select(type =>
    {
        var (key, date) = AddressOf(type.Key);
        return new InitialDocument(type.App, type.Type, key, date, JsonDocument.Parse(JsonOf(type.App, type.Type)).RootElement.Clone());
    })]);
}
