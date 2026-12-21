---
paths:
  - "src/AppRack/Apps/**"
  - "src/AppRack/Data/**"
  - "src/AppRack/wwwroot/**"
---

# App data (`AppData` table, `/api/data`)

## Model

- All mini apps share one table. A document is a JSON object addressed `{app}/{type}/{key}`.
- Do not add tables or endpoints for app data. A new kind of data is a new type in the registry.
- Every user can read and write all documents (no per-user data yet).
- Writes carry the revision in `If-Match`; a stale revision returns 412. Deletes are soft (`Deleted`).
- Times are UTC.

## New type

1. Register it in `src/AppRack/Apps/Schemas/types.json` with `key`:
   - `singleton`: one document, key `default`
   - `day` (`YYYY-MM-DD`) or `month` (`YYYY-MM`): one document per period
   - `id`: one document per item (POST lets the server pick the ID, or PUT with a lowercase UUID)
2. Add `Apps/Schemas/{app}/{type}.schema.json` (JSON Schema 2020-12) and `{type}.example.json` with realistic data
   that uses every property of the schema, optional ones too, and at least one item in every list.
3. Schema rules: closed objects (`additionalProperties: false`), everything the app always writes in `required`,
   `format: uuid` / `date` / `date-time` where it applies, `version` as `const` for a versioned format. Limits
   (`maxLength`, `minimum`, ...) must match the limits of the form in the app.
4. The server refuses every document that does not match the schema (API 400 with `message` and `errors`; the database
   context throws `InvalidAppDataException` for any other write). The schema must therefore describe exactly what the
   app writes: check the app's save code against it.
5. Keep documents small. Data that grows over time belongs in separate documents (`id`, `day`, `month`), not in one
   large JSON.

## Changing a format

- Names of apps, types and properties are stable. A format change means, in the same change: bump `version`, update
  the schema, the example, a migration in the app (convert on load) and the MCP model that reads it.
- Only the current version can be saved. Stored documents of an older version stay as they are until the app converts
  them; an MCP tool reading such a document returns an error that asks the user to open the app.

## Initial data

- `src/AppRack/Data/Seed/app-data.json` holds the documents a new database starts with, so a fresh clone shows the
  same content. EF Core seeding (`Data/InitialData.cs`) writes them only into a database without users and documents.
- Refresh it from the local database with `dotnet run --project src/AppRack -- export-seed` (reads `data/app.db`, never
  changes it). A format change must update the documents in this file too; `AppDataSchemaTests` checks them.
- Tests start with an empty database; pass `InitialData` to `AppRackFactory` to test seeded data.

## Database schema

- The database schema is final: two tables, `AppData` and `Users`. Never change `AppDbContext` or its entities and
  never add a migration; new data is always a new type in `types.json`.
