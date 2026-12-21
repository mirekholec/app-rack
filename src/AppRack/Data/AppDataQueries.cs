using AppRack.Apps;

namespace AppRack.Data;

/// <summary>
/// Queries over <see cref="AppDataItem"/> for MCP tools: by a model marked with <see cref="AppDataSchemaAttribute"/>,
/// so the app and type always come from the model. Only live (not deleted) documents. Read the value with
/// <see cref="AppDataModels.ReadAs{TModel}"/>.
/// </summary>
public static class AppDataQueries
{
    /// <summary>Key of the only document of a singleton type.</summary>
    public const string DefaultKey = "default";

    public static IQueryable<AppDataItem> ForType<TModel>(this IQueryable<AppDataItem> items) where TModel : class
    {
        var schema = AppDataModels.SchemaOf(typeof(TModel));
        return items.Live(schema.App, schema.Type);
    }

    public static IQueryable<AppDataItem> ForDocument<TModel>(this IQueryable<AppDataItem> items, string key = DefaultKey)
        where TModel : class =>
        items.ForType<TModel>().Where(item => item.Key == key);

    /// <summary>Live documents of a type given by name; for the data API, which works with any registered type.</summary>
    internal static IQueryable<AppDataItem> Live(this IQueryable<AppDataItem> items, string app, string type) =>
        items.Where(item => item.App == app && item.Type == type && item.Deleted == null);
}
