---
paths:
  - "src/AppRack/Tools/**"
  - "src/AppRack/Skills/**"
  - "src/AppRack/Documentation/**"
  - "src/AppRack/AppRack.csproj"
---

# MCP tools (`src/AppRack/Tools`)

## Structure: Queries, Commands, Tool

- One folder per tool: `Tools/{ToolName}/` with `{ToolName}Tool.cs`, a Query (reads) or a Command (writes), and the
  input/output models. Folder, class and name match: `get-quick-start-tips` = `Tools/GetQuickStartTips/GetQuickStartTipsTool`.
- The Tool class only describes the tool and calls the Query/Command. Data access lives in the Query/Command.
- Register the Query/Command (scoped) and the tool in `Tools/McpSetup.cs`.
- The server is stateless Streamable HTTP on `/mcp`, every signed-in user can call every tool.

## Naming and descriptions

- Kebab-case name starting with a verb: `get-` one object, `list-` several, `search-` a search, `add-` / `update-` /
  `move-` / `delete-` / `complete-` for changes.
- English title and description. The description says what the tool returns and when to use it, useful for a model.
- Set all annotations (`ReadOnly`, `Destructive`, `Idempotent`, `OpenWorld`) and `UseStructuredContent = true`.
- Add at least one `[ToolExample(title, input, output)]` to the tool method: JSON of the arguments and of the structured
  result with realistic data. `/docs` shows it; `McpServerTests` checks it against the input and output schema.
- Add a keyword for the new tool to `ServerInfo.Description` in `McpSetup.cs` (keep it a short list).

## Data and outputs

- Every document type a tool reads or writes has one model marked `[AppDataSchema("{app}", "{type}", Version = n)]`
  (`Stored{Name}`, next to the tool) that mirrors the schema: the same properties, `required` init properties exactly
  where the schema requires them, nullable exactly where a value may be missing or null, `Guid` / `DateOnly` /
  `DateTimeOffset` only with format `uuid` / `date` / `date-time`, lists for arrays, `Dictionary<string, T>` for maps.
  `AppDataSchemaTests` checks it and the round trip of the example through the model.
- Read: `db.AppData.ForDocument<TModel>(key)` or `ForType<TModel>()` (live documents only), then `item.ReadAs<TModel>()`.
  App, type and version come from the attribute; a missing value or another version throws `InvalidDataException`.
- Write (Command): load with `AsTracking()`, change the model, `item.WriteAs(model, now)` (bumps `Revision`), save.
  Saving checks the document against its schema.
- Never touch the JSON directly in `Tools/` (no `JsonSerializer.Deserialize`, `JsonElement`, `item.Value =`, queries by
  app or type name, `ExecuteUpdate`); `AppDataSchemaTests.ToolsReachDocumentsOnlyThroughModels` fails on it.
- `McpServerTests.EveryToolWorksOnTheExampleData` calls every tool with its `[ToolExample]` inputs on a database with
  the example of every type, stored under key `default`, day `2026-01-15`, month `2026-01` or ID
  `6a3f2c1e-8b4d-4e5f-9a1b-2c3d4e5f6a7b` (`tests/.../Infrastructure/Examples.cs`). Only `RESOURCE_NOT_FOUND` may fail;
  use these keys in tool examples so the examples really run.
- No `DateTime` in outputs: use `DateTimeOffset` or `DateOnly`.

## Errors

- Throw, do not return errors: `ToolException.Validation(...)`, `ToolException.NotFound(...)`, or
  `InvalidDataException` for broken stored data. `ToolErrorFilter` turns them into `{ code, message, recovery }`.
  Other exceptions are logged and returned as a generic message.

## Skills (MCP Skills extension, SEP-2640)

- A demo of the experimental `ModelContextProtocol.Extensions.Skills` package (diagnostic `MCPEXP005`, suppressed
  only in the files that use it). Not for agent instructions about this repository: those are in `.claude/skills`.
- One folder per skill: `src/AppRack/Skills/{name}/SKILL.md` with frontmatter `name` (equal to the folder name) and
  `description` (what it does and when to use it), plus any other files it links to. Nothing to register:
  `WithSkillsFromSubdirectories` in `McpSetup.cs` serves every folder, `/docs` shows it on the Skills tab.
- Name tools in backticks (`get-quick-start-tips`); `McpServerTests.SkillsNameOnlyToolsTheServerHas` fails on a tool
  the server does not have. A new skill bumps the minor version, a changed skill the patch version.

## Version

- `<Version>` in `AppRack.csproj` is `serverInfo.version`. Bump it with every MCP change: patch for a fix, minor for a
  new tool/parameter/field, major for a breaking change. Changes in mini apps alone do not bump it.
