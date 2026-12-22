using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AppRack.Auth;
using AppRack.Tools;
using AppRack.Tools.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Extensions.Skills;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// The Skills extension is experimental in the SDK (MCPEXP005); App Rack uses it on purpose as a demo.
#pragma warning disable MCPEXP005

namespace AppRack.Documentation;

/// <summary>
/// The /docs page with four tabs: how to connect an MCP client, the reference of every tool (schemas and examples),
/// the skills the server ships (MCP Skills extension) and the error format. Generated from the registered tools and
/// skills, so it never gets out of date.
/// </summary>
public sealed class DocsPage(IOptions<McpServerOptions> mcpOptions, IOptions<McpSkillsOptions> skillsOptions, AppRackSettings settings)
{
    // Relaxed escaping: the output is HTML-encoded anyway, and an apostrophe reads better than \u0027.
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly HtmlEncoder Html = HtmlEncoder.Default;

    public string Render(HttpRequest request)
    {
        var mcpUrl = OAuthEndpoints.ResourceUrl(settings.PublicOrigin(request));
        var tools = (mcpOptions.Value.ToolCollection ?? [])
            .Select(tool => tool.ProtocolTool)
            .OrderBy(tool => tool.Name, StringComparer.Ordinal)
            .ToList();
        var skills = (skillsOptions.Value.SkillCollection ?? [])
            .Select(skill => skill.ProtocolSkill)
            .OfType<Skill>()
            .OrderBy(skill => skill.Uri, StringComparer.Ordinal)
            .ToList();

        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <meta name="robots" content="noindex, nofollow">
                <title>MCP docs - App Rack</title>
                <link rel="icon" href="/favicon.svg" type="image/svg+xml">
                <link rel="stylesheet" href="/theme.css">
                <style>{{Styles}}</style>
            </head>
            <body>
            <main class="app-page">
                <header class="app-bar">
                    <a href="/" aria-label="App Rack, all apps"><img src="/favicon.svg" alt=""></a>
                    <span class="app-bar-separator" aria-hidden="true">/</span>
                    <h1><a href="/docs">MCP docs</a></h1>
                </header>
                <p class="meta">app-rack {{Html.Encode(McpSetup.ServerVersion)}} · {{tools.Count}} tool(s) · {{skills.Count}} skill(s) · {{Html.Encode(mcpUrl)}}</p>

                <nav class="tabs" role="tablist" aria-label="Sections">
                    <a role="tab" href="#connect" id="tab-connect" aria-controls="connect">Connect</a>
                    <a role="tab" href="#reference" id="tab-reference" aria-controls="reference">Reference</a>
                    <a role="tab" href="#skills" id="tab-skills" aria-controls="skills">Skills</a>
                    <a role="tab" href="#errors" id="tab-errors" aria-controls="errors">Errors</a>
                </nav>

                <section class="panel" id="connect" role="tabpanel" aria-labelledby="tab-connect">
                    {{ConnectPanel(mcpUrl)}}
                </section>

                <section class="panel" id="reference" role="tabpanel" aria-labelledby="tab-reference">
                    <p>Every tool your AI assistant can call. Open a tool for its schemas and examples.</p>
                    {{string.Concat(tools.Select(ToolSection))}}
                </section>

                <section class="panel" id="skills" role="tabpanel" aria-labelledby="tab-skills">
                    {{SkillsIntro()}}
                    {{string.Concat(skills.Select(SkillSection))}}
                </section>

                <section class="panel" id="errors" role="tabpanel" aria-labelledby="tab-errors">
                    {{ErrorsPanel()}}
                </section>
            </main>
            <script>{{Script}}</script>
            </body>
            </html>
            """;
    }

    private static string ConnectPanel(string mcpUrl)
    {
        var url = Html.Encode(mcpUrl);
        return $$"""
            <p class="lead">
                The <strong>Model Context Protocol (MCP)</strong> is an open standard that lets AI assistants use tools of
                other applications. App Rack runs an MCP server, so Claude, ChatGPT or GitHub Copilot can work with the data
                of your apps. <a href="https://modelcontextprotocol.io/docs/getting-started/intro" target="_blank" rel="noopener">Read more about MCP</a>.
            </p>

            <h2>Configuration</h2>
            <p>Most clients accept this JSON (Streamable HTTP, no API key):</p>
            {{Code(Json(new { mcpServers = new Dictionary<string, object> { ["app-rack"] = new { type = "http", url = mcpUrl } } }), "Configuration")}}
            <p class="note">
                On the first call the client opens a browser window: sign in with your App Rack user and click
                <strong>Allow</strong>. Cloud clients (claude.ai, ChatGPT) connect from the internet, so they need App Rack
                on a public https address; local clients (Claude Code, VS Code, Copilot CLI) work with this address too.
            </p>

            <div class="clients">
                <article class="client">
                    <h2>Claude</h2>
                    <h3>Claude Code</h3>
                    {{Code($"claude mcp add --transport http app-rack {mcpUrl}", "Command")}}
                    <p>Then run <code>/mcp</code> in Claude Code and choose <strong>Authenticate</strong>.</p>
                    <h3>Claude (web, desktop, mobile)</h3>
                    <ol>
                        <li>Settings, <strong>Connectors</strong>, <strong>Add custom connector</strong>.</li>
                        <li>Name <code>App Rack</code>, URL <code>{{url}}</code>, <strong>Add</strong>.</li>
                        <li><strong>Connect</strong>, sign in and allow.</li>
                    </ol>
                    <p class="links"><a href="https://support.claude.com/en/articles/11175166-getting-started-with-custom-connectors-using-remote-mcp" target="_blank" rel="noopener">Claude docs</a></p>
                </article>

                <article class="client">
                    <h2>ChatGPT</h2>
                    <ol>
                        <li>Settings, <strong>Apps &amp; Connectors</strong>, <strong>Advanced settings</strong>: turn on <strong>Developer mode</strong>.</li>
                        <li><strong>Create</strong> a connector: name <code>App Rack</code>, MCP server URL <code>{{url}}</code>, authentication <strong>OAuth</strong>.</li>
                        <li>Confirm, sign in and allow. In a chat, add App Rack from the tools menu.</li>
                    </ol>
                    <p>Which plans offer custom connectors (and whether they may write) changes over time; see the OpenAI docs.</p>
                    <p class="links"><a href="https://help.openai.com/en/articles/12584461-developer-mode-and-mcp-apps-in-chatgpt" target="_blank" rel="noopener">ChatGPT docs</a></p>
                </article>

                <article class="client">
                    <h2>GitHub Copilot</h2>
                    <h3>VS Code</h3>
                    <p>Add to <code>.vscode/mcp.json</code> (VS Code uses <code>servers</code>), then click <strong>Start</strong> above the server:</p>
                    {{Code(Json(new { servers = new Dictionary<string, object> { ["app-rack"] = new { type = "http", url = mcpUrl } } }), ".vscode/mcp.json")}}
                    <h3>Copilot CLI</h3>
                    {{Code($"copilot mcp add --transport http app-rack {mcpUrl}", "Command")}}
                    <p>Or put the configuration above into <code>~/.copilot/mcp-config.json</code>.</p>
                    <p class="links">
                        <a href="https://code.visualstudio.com/docs/copilot/customization/mcp-servers" target="_blank" rel="noopener">VS Code docs</a>
                        <a href="https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers" target="_blank" rel="noopener">Copilot CLI docs</a>
                    </p>
                </article>
            </div>
            """;
    }

    private static string ToolSection(Tool tool)
    {
        var annotations = tool.Annotations;
        var badges = new List<string>();
        if (annotations?.ReadOnlyHint == true) badges.Add("read-only");
        if (annotations?.DestructiveHint == true) badges.Add("destructive");
        if (annotations?.IdempotentHint == true) badges.Add("idempotent");
        if (annotations?.OpenWorldHint == true) badges.Add("open world");

        var examples = ToolExampleAttribute.All.GetValueOrDefault(tool.Name) ?? [];
        var exampleHtml = examples.Length == 0
            ? "<p class=\"note\">No examples.</p>"
            : string.Concat(examples.Select(example => $"""
                <div class="example">
                    <h4>{Html.Encode(example.Title)}</h4>
                    {Code(Pretty(example.Input), "Input")}
                    {Code(Pretty(example.Output), "Output")}
                </div>
                """));

        return $"""
            <details class="tool" id="{Html.Encode(tool.Name)}">
                <summary>
                    <span class="tool-name">{Html.Encode(tool.Name)}</span>
                    <span class="tool-title">{Html.Encode(tool.Title ?? string.Empty)}</span>
                    <span class="badges">{string.Concat(badges.Select(badge => $"<span class=\"badge\">{badge}</span>"))}</span>
                </summary>
                <div class="tool-body">
                    <p>{Html.Encode(tool.Description ?? string.Empty)}</p>
                    <h3>Input schema</h3>
                    {Code(Pretty(tool.InputSchema), "Input schema")}
                    <h3>Output schema</h3>
                    {(tool.OutputSchema is { } output ? Code(Pretty(output), "Output schema") : "<p class=\"note\">Text only.</p>")}
                    <h3>Examples</h3>
                    {exampleHtml}
                </div>
            </details>
            """;
    }

    private static string SkillsIntro() => """
        <p class="lead">
            An <strong>Agent Skill</strong> is a folder with a <code>SKILL.md</code>: instructions that teach the assistant
            how to do a task. With the <strong>Skills extension</strong> (SEP-2640) the MCP server ships its skills next to
            its tools, so the assistant gets the know-how together with the data.
            <a href="https://modelcontextprotocol.io/seps/2640-skills-extension" target="_blank" rel="noopener">Read the specification</a>.
        </p>
        <p>
            The client finds the skills with <code>skills/list</code> (name, description and a manifest of files with their
            SHA-256 digests) and reads each file through <code>resources/read</code> as a <code>skill://</code> resource.
            App Rack ships one demo skill; add another as a folder in <code>src/AppRack/Skills</code>.
        </p>
        <p class="note">
            The extension is new and experimental: a client without Skills support sees the files only as ordinary
            resources.
        </p>
        """;

    private static string SkillSection(Skill skill)
    {
        var name = skill.Name ?? skill.Uri;
        var root = skill.Uri[..^"SKILL.md".Length];
        var files = skill.Resources.Entries ?? [];

        var rows = string.Concat(files.Select(file => $"""
            <tr><td><code>{Html.Encode(file.Uri)}</code></td><td>{file.Size:N0}&nbsp;B</td></tr>
            """));

        // The text of each file comes from the skill folder, the same bytes the server serves.
        var contents = string.Concat(files.Select(file =>
        {
            var path = Path.Combine(McpSetup.SkillsDirectory, name, Uri.UnescapeDataString(file.Uri[root.Length..]));
            return File.Exists(path)
                ? $"<h3>{Html.Encode(file.Uri[root.Length..])}</h3>{Code(File.ReadAllText(path), file.Uri)}"
                : string.Empty;
        }));

        return $"""
            <details class="tool" id="skill-{Html.Encode(name)}">
                <summary>
                    <span class="tool-name">{Html.Encode(name)}</span>
                    <span class="badges"><span class="badge">{files.Count} file(s)</span></span>
                </summary>
                <div class="tool-body">
                    <p>{Html.Encode(skill.Description ?? string.Empty)}</p>
                    <h3>Files</h3>
                    <table>
                        <thead><tr><th>Resource</th><th>Size</th></tr></thead>
                        <tbody>{rows}</tbody>
                    </table>
                    <h3>Entry from skills/list</h3>
                    {Code(Pretty(JsonSerializer.Serialize(skill, McpSkillsJsonContext.Default.Skill)), "Entry")}
                    {contents}
                </div>
            </details>
            """;
    }

    private static string ErrorsPanel() => $$"""
        <p>
            A failed tool call returns <code>isError: true</code> and one text block with JSON:
            <code>code</code> for programs, <code>message</code> with what went wrong and <code>recovery</code> with what
            the assistant should do next.
        </p>
        <table>
            <thead><tr><th>Code</th><th>Meaning</th></tr></thead>
            <tbody>
                <tr><td><code>{{ToolErrorCodes.ValidationFailed}}</code></td><td>The input breaks a rule of the tool. Fix the arguments and call again.</td></tr>
                <tr><td><code>{{ToolErrorCodes.ResourceNotFound}}</code></td><td>The requested record does not exist.</td></tr>
                <tr><td><code>{{ToolErrorCodes.InternalError}}</code></td><td>Unexpected failure or broken stored data; retrying will not help.</td></tr>
            </tbody>
        </table>
        <h2>Examples</h2>
        {{string.Concat(ErrorExamples().Select(error => Code(error, "Error")))}}
        """;

    /// <summary>A code block with a copy button.</summary>
    private static string Code(string text, string label) => $"""
        <div class="code">
            <button type="button" class="copy" aria-label="Copy {Html.Encode(label)}" title="Copy">{CopyIcon}</button>
            <pre><code>{Html.Encode(text)}</code></pre>
        </div>
        """;

    private static string Pretty(JsonElement json) => JsonSerializer.Serialize(json, Indented);

    private static string Pretty(string json) => Pretty(JsonDocument.Parse(json).RootElement);

    private static string Json(object value) => JsonSerializer.Serialize(value, Indented);

    // Examples come from the real error types, not from hand-written JSON.
    private static IEnumerable<string> ErrorExamples() => new[]
    {
        ToolException.Validation("The title must not be empty.").Error,
        ToolException.NotFound("Tip 6f1c2a0e-4b7d-4c1e-9a53-2d8e7b1f0c44 does not exist.", "call get-quick-start-tips for valid ids").Error,
        ToolErrorFilter.ToError(new InvalidOperationException())
    }.Select(error => Pretty(error.ToJson()));

    private const string CopyIcon = """<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="9" y="9" width="12" height="12" rx="2"/><path d="M5 15H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v1"/></svg>""";

    private const string CheckIcon = """<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round"><path d="M5 12.5l4.5 4.5L19 7.5"/></svg>""";

    private const string Styles = """
        .app-bar h1 a { padding: 2px 0; }
        h2 { margin: 28px 0 10px; font-size: 17px; letter-spacing: -0.01em; }
        h3 { margin: 18px 0 8px; font-size: 14px; }
        h4 { margin: 0 0 8px; font-size: 13px; color: var(--color-text-secondary); }
        p, li, td { line-height: 1.55; color: var(--color-text-secondary); }
        a { color: var(--color-link); }
        a:hover { color: var(--color-link-hover); }
        code, pre { font-family: var(--font-mono); font-size: 13px; }
        .meta { margin: -12px 0 20px; color: var(--color-text-muted); font-family: var(--font-mono); font-size: 12px; overflow-wrap: anywhere; }
        .lead { margin-top: 0; font-size: 15px; }
        .note { font-size: 14px; color: var(--color-text-muted); }

        .tabs { display: flex; gap: 4px; margin: 0 0 24px; border-bottom: 1px solid var(--color-border); }
        .tabs a { margin-bottom: -1px; padding: 10px 14px; border-bottom: 2px solid transparent; color: var(--color-text-muted); font-size: 14px; font-weight: 600; text-decoration: none; }
        .tabs a:hover { color: var(--color-text); }
        .tabs a[aria-selected="true"] { border-bottom-color: var(--color-primary); color: var(--color-text); }
        .js .panel[hidden] { display: none; }

        .code { position: relative; margin: 8px 0 12px; }
        .code pre { margin: 0; padding: 12px 44px 12px 14px; overflow-x: auto; border: 1px solid var(--color-border); border-radius: var(--radius); background: var(--color-surface-subtle); }
        .copy { position: absolute; top: 6px; right: 6px; display: grid; place-items: center; width: 30px; height: 30px; padding: 0; border: 1px solid var(--color-border); border-radius: var(--radius-sm); background: var(--color-surface); color: var(--color-text-muted); cursor: pointer; }
        .copy:hover { border-color: var(--color-border-strong); color: var(--color-text); }
        .copy.copied { border-color: var(--color-accent); color: var(--color-primary); }

        .clients { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; margin-top: 24px; }
        .client { padding: 4px 20px 12px; border: 1px solid var(--color-border); border-radius: var(--radius-lg); }
        .client h2 { margin-top: 16px; }
        .client ol { padding-left: 20px; }
        .links { display: flex; flex-wrap: wrap; gap: 16px; font-size: 14px; }

        .tool { margin: 10px 0; border: 1px solid var(--color-border); border-radius: var(--radius-lg); }
        .tool[open] { border-color: var(--color-border-strong); }
        .tool summary { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 12px; padding: 14px 18px; cursor: pointer; list-style: none; }
        .tool summary::-webkit-details-marker { display: none; }
        .tool summary::before { content: ""; width: 7px; height: 7px; border-right: 2px solid var(--color-text-muted); border-bottom: 2px solid var(--color-text-muted); transform: rotate(-45deg); transition: transform 0.15s ease; }
        .tool[open] summary::before { transform: rotate(45deg); }
        .tool-name { font-family: var(--font-mono); font-size: 14px; font-weight: 600; color: var(--color-text); }
        .tool-title { color: var(--color-text-muted); font-size: 14px; }
        .badges { display: flex; flex-wrap: wrap; gap: 6px; margin-left: auto; }
        .badge { padding: 2px 8px; border-radius: 999px; background: var(--color-primary-soft); color: var(--color-text); font-size: 12px; }
        .tool-body { padding: 0 18px 8px; border-top: 1px solid var(--color-border); }
        .example { margin: 0 0 16px; }

        table { width: 100%; border-collapse: collapse; margin: 12px 0 8px; font-size: 14px; }
        th, td { padding: 8px 10px; border-bottom: 1px solid var(--color-border); text-align: left; vertical-align: top; }
        th { color: var(--color-text-muted); font-weight: 600; }
        """;

    // Tabs follow the URL hash (#connect, #reference, #skills, #errors); without JavaScript all sections are shown.
    private const string Script = $$"""
        (function () {
            "use strict";
            document.documentElement.classList.add("js");
            const tabs = Array.from(document.querySelectorAll('[role="tab"]'));
            const panels = Array.from(document.querySelectorAll('[role="tabpanel"]'));

            function show() {
                const target = location.hash.slice(1);
                const tool = target && document.getElementById(target);
                const panel = panels.find(p => p.id === target) || (tool && tool.closest(".panel")) || panels[0];
                if (tool && tool.tagName === "DETAILS") tool.open = true;
                panels.forEach(p => { p.hidden = p !== panel; });
                tabs.forEach(t => t.setAttribute("aria-selected", String(t.getAttribute("aria-controls") === panel.id)));
            }

            window.addEventListener("hashchange", show);
            show();

            document.addEventListener("click", async event => {
                const button = event.target.closest(".copy");
                if (!button) return;
                const text = button.parentElement.querySelector("pre").innerText;
                try {
                    await navigator.clipboard.writeText(text);
                    button.classList.add("copied");
                    button.innerHTML = '{{CheckIcon}}';
                    setTimeout(() => { button.classList.remove("copied"); button.innerHTML = '{{CopyIcon}}'; }, 1500);
                } catch {
                    getSelection().selectAllChildren(button.parentElement.querySelector("pre"));
                }
            });
        })();
        """;
}

public static class DocsEndpoints
{
    public static IEndpointRouteBuilder MapDocs(this IEndpointRouteBuilder endpoints)
    {
        // Only for signed-in users; the browser is sent to the login page and back.
        endpoints.MapGet("/docs", async (HttpContext context, DocsPage page) =>
        {
            var login = await context.AuthenticateAsync(AuthSetup.CookieScheme);
            if (!login.Succeeded)
            {
                return Results.Redirect(LoginEndpoints.LoginUrl(context.Request.Path));
            }

            if (login.Principal!.MustChangePassword())
            {
                return Results.Redirect(LoginEndpoints.PasswordChangeUrl(context.Request.Path));
            }

            context.Response.Headers.CacheControl = "no-store";
            return Results.Content(page.Render(context.Request), "text/html; charset=utf-8");
        });
        return endpoints;
    }
}
