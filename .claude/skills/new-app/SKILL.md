---
name: new-app
description: Creates a new mini app in App Rack, from the user's plain-language idea to a working page with launcher tile, registered data types, JSON schemas, examples and green tests, then offers MCP tools. Use whenever the user asks for a new app, tool, tracker, list or page in the rack ("make an app for...", "I want to track...", "add a new app"), even when they do not say "app".
---

# New mini app

The user describes the app in plain language and does not write code. Do the whole change yourself and ask only about
product decisions. Details live in the rules; read them before you write files:

- `.claude/rules/mini-apps.md`: folder, page template, header, look, how the page saves data
- `.claude/rules/app-data.md`: types, keys, schemas, examples, format versions
- `.claude/rules/mcp-tools.md`: MCP tools (only in step 6)
- skill `color-schema` (`.claude/skills/color-schema/SKILL.md`): colors, and the blue of the app's favicon and tile

## 1. Ask first (one message, AskUserQuestion)

Always ask about the storage mode, even when the request seems clear:

- **Test mode**: data stays only in this browser (localStorage). Good for trying the idea; nothing reaches the
  database, MCP tools cannot see the data, and the data is not moved when the app switches to the database later.
- **Database**: data is saved to the App Rack database from the start, visible on every device and to MCP tools.

In the same question round ask only the product questions that change what you build (what the app keeps, what it
shows, one list vs. one document per day/month/item). If the request is vague, do not ask more: build the simplest
version and say what you left out.

## 2. Design the data (the schema is never optional)

The schema is the contract between the page, the server, the MCP tools and the tests. Every app that stores anything
has one, in test mode too.

1. Pick the app name (lowercase, dashes; it is the folder, the URL and the `app` in storage). Never a reserved name
   from `mini-apps.md` (`launcher`, `login`, `api`, `mcp`, `docs`, ...).
2. Split the data into types and pick the key of each: `singleton`, `day`, `month` or `id`. Data that grows over time
   goes into separate documents, not one big list.
3. For every type, write in the same step:
   - entry in `src/AppRack/Apps/Schemas/types.json`
   - `Apps/Schemas/{app}/{type}.schema.json`: closed objects, `required` for everything the app always writes,
     `format` (`uuid`, `date`, `date-time`), `version` as `const` (start with 1), limits that match the form
   - `Apps/Schemas/{app}/{type}.example.json`: realistic data that uses every property and has an item in every list
4. Tests that hold it together (`AppDataSchemaTests`): every type has a schema and an example, the example matches the
   schema and uses every property, the page uses only registered types (`*_TYPE` constants and
   `AppRackStorage.create("{app}")` exactly like this, one string argument), seed data matches. Later the
   `Stored{Name}` model of an MCP tool must mirror the schema and round-trip the example.

## 3. Build the page

- `src/AppRack/wwwroot/{app}/`: `index.html`, `app.css`, `app.js`, `favicon.svg`, following the page template and the
  `app-bar` header from `mini-apps.md` exactly.
- iPhone home screen icon: run `scripts/touch-icons.sh`, it makes `apple-touch-icon.png` from `favicon.svg`.
- Tile with inline SVG icon in `wwwroot/index.html`; its blue (same as the favicon) comes from the `color-schema`
  skill and is not used by another app.
- `app.js`: IIFE with `"use strict"`, a header comment naming the documents and their schema files, `*_TYPE` and
  `*_VERSION` constants, data only through `AppRackStorage.create("{app}")`. Handle load errors (never show them as
  empty data), conflicts (412) and schema errors (400) as the rules say.
- The documents the page saves must match the schema exactly: compare the save code with the schema property by
  property before you finish.
- **Test mode**: load storage with `<script src="../app-storage.js" data-test-mode></script>`. Nothing else in the app
  changes; the page shows a "Test mode" note by itself.
- **Database**: the plain `<script src="../app-storage.js"></script>`.

## 4. Check

- `dotnet test AppRack.slnx` must be green. Fix the app or the schema that is wrong; never loosen a schema or a test
  just to pass.
- Try the page in your own run (temporary `APP_DATA_DIR`, free port, see `AGENTS.md`): load, add, edit, delete,
  reload. Never touch `data/` or port 8888. Stop only what you started.

## 5. Report

Short plain-language summary in the user's language: what the app does, which mode it runs in, what you left out.
How to try it: restart with `./run.sh` (`run.bat` on Windows), open `http://127.0.0.1:8888/{app}/`.
In test mode add: to move to the database later, just ask ("switch {app} to the database"); you remove
`data-test-mode` and the test data stays behind in the browser.

## 6. Offer MCP tools (always, as the last thing)

Ask whether the user wants MCP tools so AI assistants can read or change the app's data. Propose concrete tools that
fit the app, as a short list with one line each on what an assistant would use it for:

- Read: `get-{thing}` for a singleton or one document, `list-{things}` for day/month/id documents (with a date range
  where it fits), `search-{things}` only when there is text worth searching.
- Write: only actions that make sense from a chat, e.g. `add-{thing}`, `update-{thing}`, `complete-{thing}`,
  `delete-{thing}` (destructive, propose it only when useful).
- Recommend a small set (usually 1-2 read tools, 0-2 write tools) and say which you would start with.

In test mode say that tools make sense only after the switch to the database (they read the database, not the
browser); offer to do both together.

When the user agrees, follow `.claude/rules/mcp-tools.md`: tool folder with Tool, Query/Command and models,
`Stored{Name}` model with `[AppDataSchema("{app}", "{type}", Version = n)]` mirroring the schema, `[ToolExample]`
using the example keys (`default`, `2026-01-15`, `2026-01`, `6a3f2c1e-8b4d-4e5f-9a1b-2c3d4e5f6a7b`), registration
in `McpSetup.cs` with a keyword in `ServerInfo.Description`, minor bump of `<Version>` in `AppRack.csproj`, a test of
the tool's behavior, and `dotnet test AppRack.slnx` green again.
