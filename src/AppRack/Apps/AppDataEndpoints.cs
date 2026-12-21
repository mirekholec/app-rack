using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppRack.Auth;
using AppRack.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AppRack.Apps;

/// <summary>
/// Document storage of all mini apps: <c>/api/data/{app}/{type}[/{key}]</c>. The request body of PUT and POST is the
/// document itself (a JSON object) and must match the schema of its type. Every write carries the revision the app
/// last saw (<c>If-Match</c>), so two browser windows can never silently overwrite each other: the second one gets 412.
/// </summary>
public static class AppDataEndpoints
{
    public const int MaxDocumentBytes = 4 * 1024 * 1024;

    private const string ConflictMessage =
        "The data was changed in another window or device. Reload the page so you do not overwrite those changes.";

    public static IEndpointRouteBuilder MapAppData(this IEndpointRouteBuilder endpoints)
    {
        var data = endpoints.MapGroup("/api/data/{app}/{type}").RequireAuthorization(AuthSetup.AppsPolicy);
        data.MapGet("", ListAsync);
        data.MapPost("", CreateAsync);
        data.MapGet("/{key}", GetAsync);
        data.MapPut("/{key}", PutAsync);
        data.MapDelete("/{key}", DeleteAsync);
        return endpoints;
    }

    /// <summary>All documents of a type, optionally only those with <c>Date</c> between from and to (inclusive).</summary>
    private static async Task<IResult> ListAsync(
        string app,
        string type,
        string? from,
        string? to,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        if (AppDataTypes.Find(app, type) is not { } dataType)
        {
            return UnknownType();
        }

        if (!TryParseBound(from, endOfMonth: false, out var fromDate) || !TryParseBound(to, endOfMonth: true, out var toDate))
        {
            return Error("Parameters from and to have the form YYYY-MM or YYYY-MM-DD.");
        }

        var query = db.AppData.Live(dataType.App, dataType.Type);
        if (fromDate is { } start)
        {
            query = query.Where(item => item.Date >= start);
        }

        if (toDate is { } end)
        {
            query = query.Where(item => item.Date <= end);
        }

        var items = await query.OrderBy(item => item.Date).ThenBy(item => item.Key).ToListAsync(cancellationToken);
        return Results.Ok(new AppDataListResponse([.. items.Select(ToResponse)]));
    }

    private static async Task<IResult> GetAsync(
        string app,
        string type,
        string key,
        HttpContext context,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        if (!TryResolve(app, type, key, out var dataType, out _, out var error))
        {
            return error;
        }

        var item = await db.AppData.Live(dataType.App, dataType.Type).Where(item => item.Key == key).SingleOrDefaultAsync(cancellationToken);
        return item is null ? Results.NotFound() : Document(context, item);
    }

    /// <summary>
    /// Without <c>If-Match</c> only creates the document (or restores a deleted one); with <c>If-Match</c> overwrites
    /// the document if it still has that revision. Otherwise returns 412 and changes nothing.
    /// </summary>
    private static async Task<IResult> PutAsync(
        string app,
        string type,
        string key,
        HttpContext context,
        AppDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!TryResolve(app, type, key, out var dataType, out var date, out var error))
        {
            return error;
        }

        if (!TryReadIfMatch(context, out var expectedRevision))
        {
            return InvalidRevision();
        }

        var (value, version, bodyError) = await ReadDocumentAsync(dataType, context, cancellationToken);
        if (bodyError is not null)
        {
            return bodyError;
        }

        var item = await db.AppData
            .AsTracking()
            .SingleOrDefaultAsync(item => item.App == dataType.App && item.Type == dataType.Type && item.Key == key, cancellationToken);

        var exists = item is { Deleted: null };
        if (exists ? expectedRevision != item!.Revision : expectedRevision is not null)
        {
            return Conflict(exists ? item!.Revision : null);
        }

        // A record of an "id" type created by the app must use a lowercase UUID, so one item never has two addresses.
        if (item is null && dataType.Key == AppDataKeyKind.Id && !IsClientId(key))
        {
            return Results.NotFound(new { message = "Create a new record with POST, or with PUT and a lowercase UUID key." });
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (item is null)
        {
            item = new AppDataItem { Id = Guid.NewGuid(), App = dataType.App, Type = dataType.Type, Key = key, Value = value!, Created = now };
            db.AppData.Add(item);
        }

        item.Date = dataType.Key == AppDataKeyKind.Id ? item.Date ?? DateOnly.FromDateTime(now) : date;
        item.Value = value!;
        item.SchemaVersion = version;
        item.Revision++;
        item.Updated = now;
        item.Deleted = null;

        return await TrySaveAsync(db, cancellationToken) ? Document(context, item) : Conflict(null);
    }

    /// <summary>A new record of an "id" type: the server assigns the key; <c>Date</c> comes from <c>?date=</c> or is today.</summary>
    private static async Task<IResult> CreateAsync(
        string app,
        string type,
        string? date,
        HttpContext context,
        AppDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (AppDataTypes.Find(app, type) is not { } dataType)
        {
            return UnknownType();
        }

        if (dataType.Key != AppDataKeyKind.Id)
        {
            return Error("POST creates records only for types with the key \"id\".");
        }

        DateOnly? day = null;
        if (date is not null)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return Error("Parameter date has the form YYYY-MM-DD.");
            }

            day = parsed;
        }

        var (value, version, bodyError) = await ReadDocumentAsync(dataType, context, cancellationToken);
        if (bodyError is not null)
        {
            return bodyError;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var id = Guid.NewGuid();
        var item = new AppDataItem
        {
            Id = id,
            App = dataType.App,
            Type = dataType.Type,
            Key = id.ToString(),
            Date = day ?? DateOnly.FromDateTime(now),
            SchemaVersion = version,
            Revision = 1,
            Value = value!,
            Created = now,
            Updated = now
        };
        db.AppData.Add(item);
        await db.SaveChangesAsync(cancellationToken);

        context.Response.Headers.ETag = ETag(item.Revision);
        return Results.Created($"/api/data/{dataType.App}/{dataType.Type}/{item.Key}", ToResponse(item));
    }

    /// <summary>Soft delete; requires <c>If-Match</c>. A later PUT without <c>If-Match</c> restores the document.</summary>
    private static async Task<IResult> DeleteAsync(
        string app,
        string type,
        string key,
        HttpContext context,
        AppDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (!TryResolve(app, type, key, out var dataType, out _, out var error))
        {
            return error;
        }

        if (!TryReadIfMatch(context, out var expectedRevision))
        {
            return InvalidRevision();
        }

        if (expectedRevision is null)
        {
            return Results.Json(
                new { message = "Delete requires the If-Match header with the document revision." },
                statusCode: StatusCodes.Status428PreconditionRequired);
        }

        var item = await db.AppData.AsTracking().Live(dataType.App, dataType.Type).Where(item => item.Key == key).SingleOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return Results.NotFound();
        }

        if (item.Revision != expectedRevision)
        {
            return Conflict(item.Revision);
        }

        var now = time.GetUtcNow().UtcDateTime;
        item.Deleted = now;
        item.Updated = now;
        item.Revision++;

        return await TrySaveAsync(db, cancellationToken) ? Results.NoContent() : Conflict(null);
    }

    private static bool TryResolve(
        string app,
        string type,
        string key,
        out AppDataType dataType,
        out DateOnly? date,
        out IResult error)
    {
        date = null;
        error = null!;
        dataType = AppDataTypes.Find(app, type)!;
        if (dataType is null)
        {
            error = UnknownType();
            return false;
        }

        if (!dataType.TryParseKey(key, out date))
        {
            error = Error($"Invalid key for documents of type {dataType.App}/{dataType.Type}.");
            return false;
        }

        return true;
    }

    private static bool IsClientId(string key) =>
        Guid.TryParseExact(key, "D", out var id) && id != Guid.Empty && id.ToString() == key;

    // The body is stored exactly as it came. It must be a JSON object that matches the schema of the type;
    // its "version" goes to SchemaVersion.
    private static async Task<(string? Value, int Version, IResult? Error)> ReadDocumentAsync(
        AppDataType dataType,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength > MaxDocumentBytes)
        {
            return (null, 0, DocumentTooLarge());
        }

        using var buffer = new MemoryStream();
        var block = new byte[16 * 1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(block, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxDocumentBytes)
            {
                return (null, 0, DocumentTooLarge());
            }

            buffer.Write(block, 0, read);
        }

        var value = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        try
        {
            using var document = JsonDocument.Parse(value);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return (null, 0, InvalidValue());
            }

            var errors = dataType.Validate(document.RootElement);
            if (errors.Count > 0)
            {
                return (null, 0, SchemaMismatch(dataType, errors));
            }

            var version = document.RootElement.TryGetProperty("version", out var property)
                && property.ValueKind == JsonValueKind.Number
                && property.TryGetInt32(out var number) ? number : 0;
            return (value, version, null);
        }
        catch (JsonException)
        {
            return (null, 0, InvalidValue());
        }
    }

    // If-Match: "5" (the ETag from a previous response). Missing header = null, invalid value = false.
    private static bool TryReadIfMatch(HttpContext context, out int? revision)
    {
        revision = null;
        var header = context.Request.Headers.IfMatch;
        if (header.Count == 0)
        {
            return true;
        }

        var text = header.Count == 1 ? header[0]?.Trim().Trim('"') : null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1)
        {
            return false;
        }

        revision = value;
        return true;
    }

    // YYYY-MM means the first day of the month for "from" and the last day for "to".
    private static bool TryParseBound(string? text, bool endOfMonth, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            date = day;
            return true;
        }

        if (DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            date = endOfMonth ? month.AddMonths(1).AddDays(-1) : month;
            return true;
        }

        return false;
    }

    private static async Task<bool> TrySaveAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            // Another window created the same document in the meantime (unique index on the address).
            return false;
        }
    }

    private static IResult Document(HttpContext context, AppDataItem item)
    {
        context.Response.Headers.ETag = ETag(item.Revision);
        return Results.Ok(ToResponse(item));
    }

    private static string ETag(int revision) => $"\"{revision}\"";

    private static AppDataResponse ToResponse(AppDataItem item) => new(
        item.Key,
        item.Date,
        item.SchemaVersion,
        item.Revision,
        item.Value,
        new DateTimeOffset(item.Created, TimeSpan.Zero),
        new DateTimeOffset(item.Updated, TimeSpan.Zero));

    private static IResult Conflict(int? currentRevision) =>
        Results.Json(new { message = ConflictMessage, revision = currentRevision }, statusCode: StatusCodes.Status412PreconditionFailed);

    private static IResult Error(string message) => Results.BadRequest(new { message });

    private static IResult UnknownType() =>
        Error("Unknown app or data type. Add the type to Apps/Schemas/types.json.");

    private static IResult InvalidValue() => Error("The document must be a JSON object.");

    // The message is shown in the app; the errors tell the agent what to fix in the app or in the schema.
    private static IResult SchemaMismatch(AppDataType dataType, IReadOnlyList<string> errors) =>
        Results.BadRequest(new
        {
            message = $"The data was not saved: it does not match the format of {dataType.App}/{dataType.Type} "
                + $"(Apps/Schemas/{dataType.App}/{dataType.Type}.schema.json). {string.Join("; ", errors)}",
            errors
        });

    private static IResult InvalidRevision() => Error("The If-Match header must contain one document revision, e.g. \"3\".");

    private static IResult DocumentTooLarge() =>
        Results.Json(
            new { message = $"The document is larger than {MaxDocumentBytes / (1024 * 1024)} MB." },
            statusCode: StatusCodes.Status413PayloadTooLarge);
}

public sealed record AppDataResponse(
    string Key,
    DateOnly? Date,
    int Version,
    int Revision,
    [property: JsonConverter(typeof(RawJsonConverter))] string Value,
    DateTimeOffset Created,
    DateTimeOffset Updated);

public sealed record AppDataListResponse(IReadOnlyList<AppDataResponse> Items);
