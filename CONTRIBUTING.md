# Contributing to App Rack

Thanks for your interest. App Rack is a small starter: one ASP.NET Core app, mini apps without a build step and one
MCP server. Contributions that keep it small and easy for AI coding agents to work with are the most welcome.

## Before you start

- For a bug, open an issue with steps to reproduce it.
- For a new feature, open an issue first and describe what you want to add and why, so we can agree before you spend
  time on it.
- Your own mini apps belong in your fork. The upstream repository ships only the Start and Users apps.

## Development

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) (or Docker, or the dev container).

```bash
dotnet run --project src/AppRack   # http://127.0.0.1:8888, user admin / admin on a fresh database
dotnet test AppRack.slnx           # must stay green
```

Read [AGENTS.md](AGENTS.md) and the rules in `.claude/rules/`: they describe the conventions of the repository, and
the tests check many of them.

## Pull requests

- One topic per pull request, with a short description of what changed and why.
- English only in code, comments, UI texts and MCP tool descriptions.
- Do not change `AppDbContext`, its entities or the migrations: the database schema is final.
- Bump `<Version>` in `src/AppRack/AppRack.csproj` only when the MCP server itself changes.
- `dotnet test AppRack.slnx` passes.

By contributing you agree that your contribution is licensed under the [MIT License](LICENSE).
