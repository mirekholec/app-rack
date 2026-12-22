# App Rack

Self-hosted mini apps for one person (or a few), with an MCP server so AI assistants can read the same data.

## Hard rules

- The app in `src` must run with `./run.sh` (and `run.bat` on Windows).
- English only in code, comments, UI texts and MCP tool descriptions.
- Run `dotnet test AppRack.slnx` after every change; it must stay green.
- The `data` folder and port 8888 belong to the user's running app: never delete or reset `data`. Start your own runs
  with a temporary `APP_DATA_DIR` and a free port, and stop only the processes you started.
- Every mini app page uses the layout `<main class="app-page">` (one column, max 880 px) and the same header (`app-bar`): first icon links
  to the launcher `/`, second icon with the app name links to the app home `/{app}/`. Template in
  `.claude/rules/mini-apps.md`.

## Working with the user

- The user describes results in plain language and does not write code. Do the whole change yourself: app folder and
  launcher tile, data type with schema and example, tests.
- MCP tools only when the user asks for them (the `/new-app` skill offers them at the end). The MCP server version
  (`<Version>` in `AppRack.csproj`) changes only with a change to the MCP server itself, never with a change of a mini
  app.
- Ask only about product decisions (what the app should do or show), never about files or code structure.
- When a request is vague, build the simplest version that does what was asked and say what you left out.
- Finish with a short plain-language summary and how to try it: restart with `./run.sh` (`run.bat` on Windows), then
  open http://127.0.0.1:8888/{app}/.

## Stack

- One ASP.NET Core 10 app (Minimal APIs): `src/AppRack`. Tests: `tests/AppRack.Tests` (xUnit).
- SQLite through EF Core 10, file `data/app.db`; migrations in `src/AppRack/Data/Migrations` apply at startup. The
  database schema is final: never change `AppDbContext` or its entities and never add a migration.
- A new database starts with the documents in `src/AppRack/Data/Seed/app-data.json` (EF Core seeding, only when the
  database has no users and no documents). Users are never seeded; the first user is `admin`.
- One `AppDbContext` with two tables: `AppData` (documents of all mini apps) and `Users`.
- A background service copies `app.db` to `data/backup` at least once every 24 hours and keeps the newest 7:
  `Data/DatabaseBackup.cs`.
- Frontend without a build step: static files in `src/AppRack/wwwroot`.
- Configuration only through environment variables (`.env.example`).

## Map

- `/` launcher, `/{app}/` mini apps, `/login/` login page, `/login/password/` required new password: `wwwroot`
- `/api/data/{app}/{type}/{key}` app documents: `Apps/AppDataEndpoints.cs`
- `/api/users`, `/api/me`, `/api/me/password`, `/login`, `/logout`: `Users/`, `Auth/LoginEndpoints.cs`; password rules
  `Users/PasswordPolicy.cs`
- `/mcp` MCP server and its tools: `Tools/`; OAuth for MCP clients: `Auth/OAuthEndpoints.cs`
- Agent Skills served over MCP (Skills extension, SEP-2640, demo): `Skills/{name}/SKILL.md`
- `/docs` generated MCP documentation: `Documentation/DocsPage.cs`

## Where to add things

- New mini app: skill `/new-app` (`.claude/skills/new-app/SKILL.md`), rules in `.claude/rules/mini-apps.md`
- New kind of data: `.claude/rules/app-data.md`
- New MCP tool or MCP skill: `.claude/rules/mcp-tools.md`
- Colors, icons and the blue of an app: skill `color-schema` (`.claude/skills/color-schema/SKILL.md`)

## Commands

- Run: `./run.sh` or `run.bat` (Docker Compose, http://127.0.0.1:8888, user `admin` / `admin` on a fresh database)
- Run without Docker while developing: `dotnet run --project src/AppRack` (same port, same `data` folder)
- Your own test run: `APP_DATA_DIR=<temp dir> dotnet run --project src/AppRack --no-launch-profile --urls http://127.0.0.1:<free port>`
- Test: `dotnet test AppRack.slnx`
- Save the user's current data as initial data of new databases (when they ask for it): `dotnet run --project src/AppRack -- export-seed`
