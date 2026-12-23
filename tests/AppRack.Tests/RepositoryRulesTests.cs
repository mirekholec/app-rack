using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.RegularExpressions;
using AppRack.Tests.Infrastructure;

namespace AppRack.Tests;

/// <summary>Rules of the repository that are easy to break by accident.</summary>
public sealed partial class RepositoryRulesTests
{
    // Folders in wwwroot that are not mini apps.
    private static readonly string[] NotApps = ["login"];

    private static readonly string[] SkippedFolders = [".git", "bin", "obj", "data", "node_modules", ".idea", ".vs"];

    private static readonly string[] TextExtensions =
        [".cs", ".js", ".css", ".html", ".json", ".md", ".yml", ".yaml", ".sh", ".bat", ".svg", ".csproj", ".slnx", ".example", ".gitignore", ".gitattributes", ".dockerignore", ""];

    [Fact]
    public void CodeIsEnglishOnly()
    {
        var violations = new List<string>();
        foreach (var file in TextFiles(Repository.Root))
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (CzechCharacter().IsMatch(lines[index]))
                {
                    violations.Add($"{Path.GetRelativePath(Repository.Root, file)}:{index + 1}");
                }
            }
        }

        Assert.True(violations.Count == 0, "Czech text is not allowed in the repository:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void EveryAppHasPageIconThemeAndTile()
    {
        var launcher = File.ReadAllText(Path.Combine(Repository.WwwRoot, "index.html"));
        var apps = Directory.GetDirectories(Repository.WwwRoot).Select(Path.GetFileName).Except(NotApps).ToList();
        Assert.NotEmpty(apps);

        foreach (var app in apps)
        {
            var folder = Path.Combine(Repository.WwwRoot, app!);
            var indexPath = Path.Combine(folder, "index.html");
            Assert.True(File.Exists(indexPath), $"{app}/index.html is missing.");
            Assert.True(File.Exists(Path.Combine(folder, "favicon.svg")), $"{app}/favicon.svg is missing.");

            var firstStylesheet = Stylesheet().Match(File.ReadAllText(indexPath)).Groups[1].Value;
            Assert.True(firstStylesheet == "../theme.css", $"{app}/index.html must load ../theme.css as its first stylesheet.");
            Assert.True(launcher.Contains($"href=\"/{app}/\""), $"The launcher (wwwroot/index.html) has no tile for {app}.");
        }
    }

    [Fact]
    public void EveryAppPageHasTheSharedLayoutAndHeader()
    {
        var pages = Directory.GetDirectories(Repository.WwwRoot)
            .Where(folder => !NotApps.Contains(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.GetFiles(folder, "*.html", SearchOption.AllDirectories)
                .Select(page => (App: Path.GetFileName(folder), Page: page)));

        foreach (var (app, page) in pages)
        {
            var name = Path.GetRelativePath(Repository.WwwRoot, page);
            var html = Whitespace().Replace(File.ReadAllText(page), " ");
            var depth = Path.GetRelativePath(Path.Combine(Repository.WwwRoot, app), Path.GetDirectoryName(page)!)
                .Split(Path.DirectorySeparatorChar).Count(part => part is not "." and not "");
            var toApp = string.Concat(Enumerable.Repeat("../", depth));

            Assert.True(html.Contains("<main class=\"app-page\"> <header class=\"app-bar\">"), $"{name}: <main class=\"app-page\"> must start with <header class=\"app-bar\">.");
            Assert.True(html.Contains($"<a href=\"/\" aria-label=\"App Rack, all apps\"><img src=\"{toApp}../favicon.svg\" alt=\"\"></a>"), $"{name}: the first icon of the header must link to the launcher.");
            Assert.True(html.Contains($"<h1><a href=\"/{app}/\"><img src=\"{toApp}favicon.svg\" alt=\"\">"), $"{name}: the second icon of the header must link to /{app}/.");
        }
    }

    /// <summary>iOS does not read SVG icons; without the PNG an app on the home screen has no icon of its own.</summary>
    [Fact]
    public void EveryAppPageHasAnIPhoneHomeScreenIcon()
    {
        var pages = Directory.GetDirectories(Repository.WwwRoot)
            .Where(folder => !NotApps.Contains(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.GetFiles(folder, "*.html", SearchOption.AllDirectories)
                .Select(page => (Folder: folder, Page: page)))
            .Append((Folder: Repository.WwwRoot, Page: Path.Combine(Repository.WwwRoot, "index.html")));

        foreach (var (folder, page) in pages)
        {
            var name = Path.GetRelativePath(Repository.WwwRoot, page);
            var icon = Path.Combine(folder, "apple-touch-icon.png");
            Assert.True(File.Exists(icon), $"{name}: apple-touch-icon.png is missing, run scripts/touch-icons.sh.");

            // Width and height are big-endian numbers at bytes 16 and 20 of every PNG.
            var png = File.ReadAllBytes(icon);
            Assert.Equal(180, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
            Assert.Equal(180, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));

            var href = Path.GetRelativePath(Path.GetDirectoryName(page)!, icon).Replace('\\', '/');
            Assert.True(File.ReadAllText(page).Contains($"<link rel=\"apple-touch-icon\" href=\"{href}\">"), $"{name}: the link to apple-touch-icon.png is missing.");
        }
    }

    [Fact]
    public void SourceIsNotIgnoredByGit()
    {
        // Without a git checkout (e.g. a downloaded archive) there is nothing to check.
        if (!Directory.Exists(Path.Combine(Repository.Root, ".git")))
        {
            return;
        }

        using var git = Process.Start(new ProcessStartInfo("git")
        {
            ArgumentList = { "ls-files", "--others", "--ignored", "--exclude-standard", "--directory", "--", "src", "tests" },
            WorkingDirectory = Repository.Root,
            RedirectStandardOutput = true
        })!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);

        // Build output and personal files are ignored on purpose. Anything else would be missing from the repository,
        // e.g. src/AppRack/Data/ once matched the rule for the data folder on a case-insensitive file system.
        var ignored = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !IgnoredOnPurpose().IsMatch(path))
            .ToList();
        Assert.True(ignored.Count == 0, "Source files ignored by .gitignore:\n" + string.Join("\n", ignored));
    }

    private static IEnumerable<string> TextFiles(string directory)
    {
        foreach (var file in Directory.GetFiles(directory))
        {
            var name = Path.GetFileName(file);
            if (name != ".DS_Store" && (TextExtensions.Contains(Path.GetExtension(file)) || name == "Dockerfile"))
            {
                yield return file;
            }
        }

        foreach (var child in Directory.GetDirectories(directory).Where(child => !SkippedFolders.Contains(Path.GetFileName(child))))
        {
            foreach (var file in TextFiles(child))
            {
                yield return file;
            }
        }
    }

    // Letters with Czech diacritics, written as escapes so this file passes its own test.
    [GeneratedRegex("[\u00e1\u010d\u010f\u00e9\u011b\u00ed\u0148\u00f3\u0159\u0161\u0165\u00fa\u016f\u00fd\u017e\u00c1\u010c\u010e\u00c9\u011a\u00cd\u0147\u00d3\u0158\u0160\u0164\u00da\u016e\u00dd\u017d]")]
    private static partial Regex CzechCharacter();

    [GeneratedRegex(@"(^|/)(bin/|obj/|\.DS_Store$|[^/]+\.user$)")]
    private static partial Regex IgnoredOnPurpose();

    [GeneratedRegex("""<link rel="stylesheet" href="([^"]+)">""")]
    private static partial Regex Stylesheet();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
