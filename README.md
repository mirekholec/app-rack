# App Rack

[![Build](https://github.com/mirekholec/app-rack/actions/workflows/container.yml/badge.svg)](https://github.com/mirekholec/app-rack/actions/workflows/container.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)](https://dotnet.microsoft.com/)
[![MCP server](https://img.shields.io/badge/MCP-server-2C5591.svg)](https://modelcontextprotocol.io/)

Your own rack of small web apps that an AI coding agent builds for you. You describe what you need in plain words;
the agent writes the app, its data storage and the MCP tools, so AI assistants such as Claude can then work with the
same data you see in the browser.

<p align="center">
  <img src="docs/img/architecture.png" alt="The App Rack architecture" width="785">
</p>

- **Mini apps** are plain HTML, CSS and JavaScript in a folder. No build step, no npm, nothing to set up.
- **One table** stores the data of every app as JSON documents, guarded by JSON schemas.
- **One MCP server** gives AI assistants tools that read and write those documents.
- **One container** with one volume. SQLite, no other infrastructure.
- **Ready for agents:** `AGENTS.md` and `.claude/rules/` tell the agent how to build things here, and the tests catch
  its mistakes.

It ships with two apps: **Start** (your quick start tips, also readable over MCP) and **Users** (who can sign in).

<p align="center">
  <img src="docs/img/launcher.png" alt="The App Rack launcher with the Start and Users apps" width="785">
</p>

## Quick start

You need [Docker](https://www.docker.com/products/docker-desktop/). Clone the repository (or your fork) and run:

```bash
./run.sh          # macOS, Linux
run.bat           # Windows
```

Open http://127.0.0.1:8888 and sign in as **`admin` / `admin`**. The first sign-in asks for a new password: at least
12 characters with a lowercase letter, an uppercase letter and a digit. Any later sign-in with a weaker password asks
for a new one too.
`admin` (the first user) adds and deletes users and can reset anyone's password; other users change only their own.

`-d` runs the app in the background and `--stop` stops it. Data stays in the `data` folder; delete it to start over.
A new database starts with the content in `src/AppRack/Data/Seed/app-data.json`, so every copy of the repository
opens with the same apps and data.

**Just try it, without the source code**

```bash
docker run -p 127.0.0.1:8888:8080 -v ./data:/data ghcr.io/mirekholec/app-rack:latest
```

**No Docker on your machine:** open the repository in GitHub Codespaces or a VS Code dev container; it has Docker and
the .NET SDK inside. Then run `./run.sh` in its terminal.

## Build your apps with an AI agent

Open the repository in an AI coding agent (Claude Code, GitHub Copilot, Cursor, Codex...) and say what you want.
You do not write the code, you describe the result:

> Create a mini app Habits. A monthly grid with my habits in rows and days in columns, I tick what I did.
> Keep one document per month.

> Add an MCP tool that returns my habits for a given month, so Claude can tell me how I am doing.

> Add a Reading list app: books with title, author and status (to read, reading, done). Claude should be able to
> list the books and add a new one.

> The Start app should also let me edit a tip.

The agent reads `AGENTS.md` and the rules in `.claude/rules/` and knows where everything goes: the app folder and its
tile on the launcher, the data type and its JSON schema, the MCP tool with its query or command. It finishes by running
the tests.

Then it is your turn:

1. Restart the app (`./run.sh` or `run.bat`) so the new version is built.
2. Open the app in the browser and try it. Ask the agent for changes until it does what you want.
3. Connect your AI assistant (below) and ask it about your data.

Good to know:

- **Say what, not how.** Describe what you want to see and do; leave files, schemas and tests to the agent.
- **Small steps work best.** One app or one change at a time, try it, then the next one.
- **Data is safe across changes.** When the agent changes a data format, the rules make it migrate the stored data
  instead of throwing it away. Back up the `data` folder before big changes anyway.
- **Use the Start app** for your own notes on how you work with App Rack; your AI assistant can read them over MCP.

## Connect an AI assistant (MCP)

The MCP server runs at `/mcp`. The assistant opens a browser window where you sign in with your App Rack user and
allow it.

- **Claude Code:** the repository has `.mcp.json` with the local server; approve it when Claude Code asks, then `/mcp`
  to sign in. Elsewhere: `claude mcp add --transport http app-rack http://127.0.0.1:8888/mcp`.
- **Claude (web, desktop):** Settings, Connectors, Add custom connector, paste `https://your-host/mcp`. claude.ai
  connects from the internet, so the app must run on a public https address (see [Deploy](#deploy)).
- **VS Code:** add `{ "servers": { "app-rack": { "type": "http", "url": "http://127.0.0.1:8888/mcp" } } }` to
  `.vscode/mcp.json`.

The **MCP docs** link on the launcher (`/docs`) lists every tool the assistant can use.

The server also ships a demo **skill** through the
[MCP Skills extension](https://modelcontextprotocol.io/seps/2640-skills-extension) (experimental): instructions that tell
the assistant how to use the tools, here how to turn your quick start tips into a checklist. It lives in
`src/AppRack/Skills`, and the Skills tab of `/docs` shows it. A client without Skills support sees its files only as
ordinary resources.

## How it works

```text
browser                          server (ASP.NET Core)                    AI assistant
-------                          ---------------------                    ------------
/quickstart/app.js  --PUT-->  /api/data/quickstart/tips/default  --+
                                                                    |
                              SQLite table AppData (JSON)  <--------+
                                                                    |
                              /mcp  tool get-quick-start-tips  <----+---  Claude
```

1. A mini app saves a JSON document through `app-storage.js`, for example `quickstart/tips/default`.
2. The server checks that the app and type are registered (`Apps/Schemas/types.json`) and that the document matches
   the JSON schema of its type (`Apps/Schemas/{app}/{type}.schema.json`), then stores it in the `AppData` table. A
   document that does not match is refused and the app shows why. Every save carries the document revision, so two
   windows never overwrite each other silently.
3. An MCP tool reads the same document through a model that mirrors the schema and returns it to the assistant in a
   typed shape. Data the model cannot read is an error, never empty values.
4. The schema is the contract between the app and the tool. Tests check that the example data uses every property of
   the schema, that the tool model mirrors it exactly, and that every tool works on the example data.

The launcher at `/` remembers where you dragged each tile.

## Tests: the safety net

The agent runs `dotnet test AppRack.slnx` after every change (it is in `AGENTS.md`). The tests check the data API, users,
sign-in for MCP clients, MCP conventions, schemas against example data and tools, and that every app has a page, an
icon and a tile. When a test fails, the agent sees what it broke and fixes it before you ever open the browser.

## Configuration

Only environment variables, all optional (see `.env.example`):

| Variable | Default | Meaning |
| --- | --- | --- |
| `APP_PUBLIC_URL` | from the request | Public address such as `https://apps.example.com`, used when MCP clients sign in |
| `APP_DATA_DIR` | `./data`, `/data` in the container | Folder for `app.db`, its daily backups (`backup/`), the token signing key and cookie keys |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `false` | Set `true` behind a reverse proxy that terminates https |
| `HOST`, `PORT` | `127.0.0.1`, `8888` | Where `run.sh` / `run.bat` publish the app; `HOST=0.0.0.0` opens it to your network |

## Deploy

Any host that runs a container works: a VPS with Docker, Azure Container Apps, Railway, Fly.io and so on.

- Mount a persistent volume at `/data`. It holds everything: the database, the key that signs MCP tokens and the
  keys that encrypt login cookies.
- The app keeps a copy of the database in `/data/backup` (`data/backup` locally) at least once every 24 hours and
  keeps the newest 7. The copies sit on the same volume, so copy them elsewhere for real off-site backups.
- Serve it over https. Behind a proxy set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` or `APP_PUBLIC_URL`.
- Sign in as `admin` / `admin` right after the first start and set the new password the app asks for.

**Your own image:** the workflow `.github/workflows/container.yml` runs the tests on pushes to `main`, on version tags
and on pull requests. It publishes `ghcr.io/mirekholec/app-rack` from `main` (`latest`) and from tags `v1.2.3`
(`1.2.3`). A fork publishes `ghcr.io/<your-account>/app-rack` once you enable Actions; the package is private until
you make it public in its settings on GitHub. Your agent can also build it without the Dockerfile: `dotnet publish src/AppRack /t:PublishContainer`.

## Under the hood

For the curious; the agent knows this from `AGENTS.md`.

```text
src/AppRack/
  Program.cs            startup: database, auth, MCP, endpoints
  Apps/                 /api/data, type registry and JSON schemas
  Auth/                 login cookie, OAuth for MCP clients
  Data/                 AppDbContext, entities, migrations, initial data (Seed/)
  Documentation/        /docs page
  Tools/                MCP tools (one folder per tool)
  Users/                /api/users
  wwwroot/              launcher, shared files and one folder per mini app
tests/AppRack.Tests/    the safety net
```

ASP.NET Core 10 with Minimal APIs, EF Core 10 with SQLite (migrations apply at startup), the official MCP C# SDK.

## Contributing

Issues and pull requests are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md). Found a security problem? Follow
[SECURITY.md](SECURITY.md) instead of opening a public issue.

## License

[MIT](LICENSE)

## About the author

App Rack is made by **Miroslav Holec**. I help professional developers and software teams use AI in software
development.

- I teach teams to work with AI coding agents such as Claude Code and GitHub Copilot: the principles and the setup of
  the harness, not a catalog of features.
- Corporate trainings, online workshops and conference talks on agentic engineering across the whole SDLC.
- I run my own business on mini apps like these, connected to my AI assistants through one MCP server. App Rack is
  the open-source starting point of that setup.

[holec.ai](https://holec.ai) · [mirek@miroslavholec.cz](mailto:mirek@miroslavholec.cz)
