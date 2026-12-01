#:package Microsoft.Playwright@1.65.1
// File-based apps default to native AOT, which disables the reflection JSON that Playwright needs.
#:property PublishAot=false

// Drives a running verification instance in headless Chrome and saves evidence.
// Usage (from anywhere inside the repo):
//   dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- <journey> [runId]
// Journeys: shell, hangfire. Exit code 0 = PASS. Evidence: .verify/<runId>/evidence/<HHmmss>-<journey>/

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

var journeys = new[] { "shell", "hangfire" };
var journey = args.FirstOrDefault() ?? throw new ArgumentException($"Pass a journey: {string.Join(", ", journeys)}.");

var repo = FindRepo(Directory.GetCurrentDirectory());
var runId = args.ElementAtOrDefault(1) ?? File.ReadAllText(Path.Combine(repo, ".verify", "current.txt")).Trim();
var run = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, ".verify", runId, "run.json"))).RootElement;
var webUrl = run.GetProperty("webUrl").GetString()!;
var evidence = Path.Combine(run.GetProperty("evidenceDir").GetString()!, $"{DateTime.Now:HHmmss}-{journey}");
Directory.CreateDirectory(evidence);

var log = new List<string>();
var step = 0;

using var playwright = await Playwright.CreateAsync();
// Channel "chrome" uses the installed Google Chrome, so no Playwright browser download is needed.
await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 800 } });

try
{
    Note($"journey={journey} runId={runId} web={webUrl}");
    switch (journey)
    {
        case "shell": await Shell(); break;
        case "hangfire": await Hangfire(); break;
        default: throw new ArgumentException($"Unknown journey '{journey}'. Known: {string.Join(", ", journeys)}.");
    }
    Note("RESULT PASS");
}
catch (Exception ex)
{
    Note($"RESULT FAIL {ex.Message}");
    await Shot("failure");
    Environment.ExitCode = 1;
}
finally
{
    File.WriteAllLines(Path.Combine(evidence, "journey.log"), log);
    Console.WriteLine($"Evidence: {evidence}");
}

// Loads the app, checks it reaches the API, and walks every nav link.
async Task Shell()
{
    await page.GotoAsync(webUrl);
    await Assertions.Expect(page).ToHaveTitleAsync("LeaveNow");
    await Assertions.Expect(page.GetByText("API: ok")).ToBeVisibleAsync();
    Note("Header shows 'API: ok' (health fetched through the Vite proxy from this run's API).");
    await Shot("home");

    foreach (var (link, path) in new[] { ("Profile", "/profile"), ("Settings", "/settings"), ("Jobs", "/") })
    {
        var nav = page.GetByRole(AriaRole.Link, new() { Name = link, Exact = true });
        await nav.ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(webUrl + path);
        await Assertions.Expect(nav).ToHaveAttributeAsync("aria-current", "page");
        await Assertions.Expect(page.GetByRole(AriaRole.Main)).Not.ToBeEmptyAsync();
        Note($"Clicked '{link}': url={page.Url}, link is current, main has content.");
        await Shot(link.ToLowerInvariant());
    }
}

// Opens the Hangfire dashboard and checks both background servers are registered.
async Task Hangfire()
{
    await page.GotoAsync(webUrl + "/hangfire/servers");
    await Assertions.Expect(page).ToHaveTitleAsync(new Regex("Hangfire Dashboard"));
    var rows = page.Locator("table tbody tr");
    await Assertions.Expect(rows).ToHaveCountAsync(2);
    var table = await page.Locator("table").InnerTextAsync();
    foreach (var server in new[] { "general", "browser" })
    {
        if (!table.Contains(server, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Server '{server}' not listed. Table:\n{table}");
        }
    }
    // Columns: Name, Workers, Queues, Started, Heartbeat. Browser work must run one at a time (design §4).
    await Assertions.Expect(rows.Filter(new() { HasText = "BROWSER" }).Locator("td").Nth(1)).ToHaveTextAsync("1");
    Note($"Servers table (browser server has exactly 1 worker):\n{table}");
    await Shot("servers");
}

async Task Shot(string name)
{
    var path = Path.Combine(evidence, $"{++step:00}-{name}.png");
    await page.ScreenshotAsync(new() { Path = path, FullPage = true });
    Note($"screenshot {path}");
}

void Note(string message)
{
    log.Add(message);
    Console.WriteLine(message);
}

static string FindRepo(string start)
{
    for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "LeaveNow.slnx"))) return dir.FullName;
    }
    throw new InvalidOperationException("Run from inside the LeaveNow repository.");
}
