#:package Microsoft.Playwright@1.65.1
#:package PdfPig@0.1.16
// File-based apps default to native AOT, which disables the reflection JSON that Playwright needs.
#:property PublishAot=false

// Drives a running verification instance in headless Chrome and saves evidence.
// Usage (from anywhere inside the repo):
//   dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- <journey> [runId]
// Journeys: shell, hangfire, jobs, sites, scoring, tailoring, applying. Exit code 0 = PASS. Evidence: .verify/<runId>/evidence/<HHmmss>-<journey>/

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using UglyToad.PdfPig;

var journeys = new[] { "shell", "hangfire", "jobs", "sites", "scoring", "tailoring", "applying" };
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
        case "jobs": await Jobs(); break;
        case "sites": await Sites(); break;
        case "scoring": await Scoring(); break;
        case "tailoring": await Tailoring(); break;
        case "applying": await Applying(); break;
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

// Loads the app, checks it reaches the API, walks every nav link, and checks the bot is off in a verification run.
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

    await page.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true }).ClickAsync();
    await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = "Telegram" })).ToContainTextAsync("Telegram not set up");
    Note("Settings shows 'Telegram not set up': launch.ps1 passes an empty bot token, so the bot never starts in a verification run.");
    await Shot("telegram");

    await ProfileSkillLevel();
}

// Types a profile by hand with a skill, sets the skill's level, years and group, saves, and checks they survive a reload.
async Task ProfileSkillLevel()
{
    await page.GetByRole(AriaRole.Link, new() { Name = "Profile", Exact = true }).ClickAsync();
    await page.GetByLabel("Full name").FillAsync("Aisha Rahman");
    var skills = page.GetByRole(AriaRole.Group, new() { Name = "Skills" });
    var csharp = skills.Locator("[data-skill='C#']");
    if (await csharp.CountAsync() == 0)
    {
        await skills.GetByRole(AriaRole.Button, new() { Name = "Add skill" }).ClickAsync();
        await skills.GetByLabel("Skill", new() { Exact = true }).Last.FillAsync("C#");
    }

    var level = csharp.GetByLabel("Level");
    var next = await level.InputValueAsync() == "Strong" ? "Expert" : "Strong";
    await level.SelectOptionAsync(next);
    await csharp.GetByLabel("Years").FillAsync("6");
    await csharp.GetByLabel("Group").FillAsync("Backend");
    await page.GetByRole(AriaRole.Button, new() { Name = "Save profile" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
    Note($"Profile saved with skill C#, 6 years, level {next}, group Backend.");
    await Shot("profile-saved");

    await page.ReloadAsync();
    await Assertions.Expect(skills.Locator("[data-skill='C#']").GetByLabel("Level")).ToHaveValueAsync(next);
    await Assertions.Expect(skills.Locator("[data-skill='C#']").GetByLabel("Years")).ToHaveValueAsync("6");
    await Assertions.Expect(skills.Locator("[data-skill='C#']").GetByLabel("Group")).ToHaveValueAsync("Backend");
    Note($"After a reload the C# skill still shows level {next}, 6 years and group Backend.");
    await Shot("profile-reloaded");
}

// Approves a below-threshold fixture job from the Jobs page, waits for the fixture tailor (never Claude) to tailor it,
// and reads the downloaded PDF back with PdfPig. The job applies on the company's site, so once tailored it is handed to
// the user as Needs manual.
async Task Tailoring()
{
    await EnsureProfile();
    await page.GetByRole(AriaRole.Link, new() { Name = "Jobs", Exact = true }).ClickAsync();
    await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
    if (await NoJobsYet())
    {
        await SetUpAndScan();
    }

    var hooli = page.Locator("tbody > tr").Filter(new() { HasText = "Hooli" });
    await Assertions.Expect(hooli).ToContainTextAsync(new Regex("Below threshold|Tailored|Needs manual"), new() { Timeout = 90_000 });
    var approve = hooli.GetByRole(AriaRole.Button, new() { Name = "Approve Platform Engineer" });
    if (await approve.CountAsync() > 0)
    {
        await Shot("before-approve");
        await approve.ClickAsync();
        Note("Clicked Approve on the below-threshold Platform Engineer job at Hooli.");
    }

    await Assertions.Expect(hooli).ToContainTextAsync("Needs manual", new() { Timeout = 90_000 });
    await Assertions.Expect(hooli).ToContainTextAsync("Apply on the company's site");
    await Assertions.Expect(hooli.GetByRole(AriaRole.Button, new() { Name = "Approve Platform Engineer" })).ToHaveCountAsync(0);
    Note("The job was tailored, then the apply tick handed it over as 'Needs manual' because it applies on the company's site.");
    await Shot("needs-manual");

    await hooli.GetByRole(AriaRole.Button, new() { Name = "Why?" }).ClickAsync();
    var applications = page.GetByRole(AriaRole.Region, new() { Name = "Applications for Platform Engineer" });
    await Assertions.Expect(applications).ToContainTextAsync("Sent to you to apply yourself");
    Note($"Its details list the hand-over:\n{await applications.InnerTextAsync()}");
    await Shot("handed-over");

    await CheckResumePdf(hooli);

    await page.GetByLabel("Status").SelectOptionAsync("NeedsManual");
    await Assertions.Expect(page.Locator("tbody > tr")).ToHaveCountAsync(1);
    await Assertions.Expect(hooli).ToContainTextAsync("Needs manual");
    Note("Status filter 'Needs manual' shows only the Hooli job.");
    await Shot("needs-manual-filter");
}

// Downloads a job's tailored resume, reads it back with PdfPig, and renders it again without tailoring.
async Task CheckResumePdf(ILocator row)
{
    var link = row.GetByRole(AriaRole.Link, new() { Name = "Resume PDF" });
    var href = await link.GetAttributeAsync("href") ?? throw new InvalidOperationException("Resume PDF link has no href.");
    var response = await page.APIRequest.GetAsync(webUrl + href);
    if (!response.Ok || response.Headers["content-type"] != "application/pdf")
    {
        throw new InvalidOperationException($"{href} returned {response.Status} {response.Headers.GetValueOrDefault("content-type")}.");
    }

    var bytes = await response.BodyAsync();
    var pdfPath = Path.Combine(evidence, "resume.pdf");
    await File.WriteAllBytesAsync(pdfPath, bytes);
    using var pdf = PdfDocument.Open(bytes);
    var text = string.Join(" ", pdf.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    foreach (var expected in new[] { "Aisha Rahman", "Initech", "Software Engineer", "C#", "EXPERIENCE" })
    {
        if (!text.Contains(expected))
        {
            throw new InvalidOperationException($"The PDF doesn't contain '{expected}'. Text:\n{text}");
        }
    }

    if (pdf.NumberOfPages is < 1 or > 2)
    {
        throw new InvalidOperationException($"The PDF has {pdf.NumberOfPages} pages.");
    }

    Note($"Downloaded {href} ({bytes.Length} bytes, {pdf.NumberOfPages} page(s)) to {pdfPath}; PdfPig reads the name, the role and the skill.");

    var rendered = await page.APIRequest.PostAsync($"{webUrl}{href}/render", new() { Headers = new Dictionary<string, string> { ["X-LeaveNow"] = "1" } });
    if (rendered.Status != 204)
    {
        throw new InvalidOperationException($"POST {href}/render returned {rendered.Status}: {await rendered.TextAsync()}");
    }
    using var again = PdfDocument.Open(await (await page.APIRequest.GetAsync(webUrl + href)).BodyAsync());
    if (!string.Join(" ", again.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text)).Contains("Aisha Rahman"))
    {
        throw new InvalidOperationException("The rendered-again PDF lost the name.");
    }
    Note($"POST {href}/render rebuilt the PDF without tailoring again ({again.NumberOfPages} page(s)).");
}

// Approves the quick-apply Data Analyst job, answers the form question nobody knew from Settings, checks the dry run
// stopped before Submit, then turns dry run off and sees the fixture form submitted. Never opens a real site.
async Task Applying()
{
    await EnsureProfile();
    await page.GetByRole(AriaRole.Link, new() { Name = "Jobs", Exact = true }).ClickAsync();
    await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
    if (await NoJobsYet())
    {
        await SetUpAndScan();
    }

    const string authorised = "Are you authorised to work in Malaysia?";
    const string heardFrom = "How did you hear about this job?";
    await page.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true }).ClickAsync();
    await page.GetByLabel("Expected monthly salary").FillAsync("9000");
    await page.GetByRole(AriaRole.Button, new() { Name = "Save preferences" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
    Note("Preferences saved with an expected monthly salary of 9000, for the form's salary field.");
    await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);

    if (await page.GetByText(authorised, new() { Exact = true }).CountAsync() == 0)
    {
        await page.GetByLabel("Question", new() { Exact = true }).FillAsync(authorised);
        await page.GetByLabel("Answer", new() { Exact = true }).FillAsync("Yes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add answer" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel($"Answer to {authorised}")).ToHaveValueAsync("Yes");
    }
    Note($"The answer bank knows '{authorised}' = Yes, but not '{heardFrom}'.");
    await Shot("bank");

    await page.GetByRole(AriaRole.Link, new() { Name = "Jobs", Exact = true }).ClickAsync();
    var analyst = page.Locator("tbody > tr").Filter(new() { HasText = "Umbrella Sdn Bhd" });
    await Assertions.Expect(analyst).ToContainTextAsync("Quick apply on LinkedIn", new() { Timeout = 90_000 });
    await analyst.GetByRole(AriaRole.Button, new() { Name = "Approve Data Analyst" }).ClickAsync();
    Note("Clicked Approve on the below-threshold Data Analyst job at Umbrella, a quick apply on LinkedIn.");
    await Shot("approved");

    await page.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true }).ClickAsync();
    var questions = page.GetByRole(AriaRole.Region, new() { Name = "Open questions" });
    await Assertions.Expect(questions).ToContainTextAsync(heardFrom, new() { Timeout = 90_000 });
    await Assertions.Expect(questions.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(1);
    await Assertions.Expect(questions).Not.ToContainTextAsync(authorised);
    Note($"The fixture form stopped at the one question the bank doesn't know:\n{await questions.InnerTextAsync()}");
    await Shot("question");

    var question = questions.GetByRole(AriaRole.Listitem).Filter(new() { HasText = heardFrom });
    await question.GetByLabel($"Answer to {heardFrom}").SelectOptionAsync("LinkedIn");
    await question.GetByRole(AriaRole.Button, new() { Name = "Save answer" }).ClickAsync();
    await Assertions.Expect(questions).ToHaveCountAsync(0);
    await Assertions.Expect(page.GetByLabel($"Answer to {heardFrom}")).ToHaveValueAsync("LinkedIn");
    Note("Answered 'LinkedIn' in Settings: the question closed and the answer is now in the bank.");
    await Shot("answered");

    var linkedIn = page.GetByRole(AriaRole.Region, new() { Name = "Job sites" }).GetByRole(AriaRole.Listitem, new() { Name = "LinkedIn", Exact = true });
    var dryRun = linkedIn.GetByLabel("Dry run only: fill forms but stop before Submit");
    await Assertions.Expect(dryRun).ToBeCheckedAsync();
    var thumbnail = linkedIn.GetByRole(AriaRole.Img, new() { Name = "Dry run of Data Analyst at Umbrella Sdn Bhd" });
    await Assertions.Expect(thumbnail).ToBeVisibleAsync(new() { Timeout = 90_000 });
    var shot = await page.APIRequest.GetAsync(webUrl + await thumbnail.GetAttributeAsync("src"));
    if (!shot.Ok || shot.Headers["content-type"] != "image/png")
    {
        throw new InvalidOperationException($"The dry-run screenshot returned {shot.Status} {shot.Headers.GetValueOrDefault("content-type")}.");
    }
    await File.WriteAllBytesAsync(Path.Combine(evidence, "dry-run-form.png"), await shot.BodyAsync());

    var apiLog = Path.Combine(repo, ".verify", runId, "api.log");
    const string submitted = "form submitted for https://example.com/fixture/linkedin/5";
    if (ReadShared(apiLog).Contains(submitted))
    {
        throw new InvalidOperationException("The dry run submitted the form.");
    }
    Note("LinkedIn is still dry run only; its latest dry run shows the filled form, saved as dry-run-form.png, and api.log has no 'form submitted' line.");
    await Shot("dry-run");

    await dryRun.ClickAsync();
    await Assertions.Expect(dryRun).Not.ToBeCheckedAsync();
    Note("Turned dry run off for LinkedIn.");

    await page.GetByRole(AriaRole.Link, new() { Name = "Jobs", Exact = true }).ClickAsync();
    await Assertions.Expect(analyst).ToContainTextAsync("Applied", new() { Timeout = 90_000 });
    await analyst.GetByRole(AriaRole.Button, new() { Name = "Why?" }).ClickAsync();
    var applications = page.GetByRole(AriaRole.Region, new() { Name = "Applications for Data Analyst" });
    await Assertions.Expect(applications).ToContainTextAsync("Applied");
    await Assertions.Expect(applications).ToContainTextAsync("Dry run: filled, not sent");
    await Assertions.Expect(applications).ToContainTextAsync("Stopped at a question");
    var line = ReadShared(apiLog).Split('\n').FirstOrDefault(l => l.Contains(submitted))
        ?? throw new InvalidOperationException("api.log has no 'form submitted' line after dry run was turned off.");
    Note($"The job is Applied. Its applications, newest first:\n{await applications.InnerTextAsync()}\napi.log: {line.Trim()}");
    await Shot("applied");
}

// The API holds its log open, so read it with sharing.
static string ReadShared(string path)
{
    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    return new StreamReader(stream).ReadToEnd();
}

// Types a name and one role into the profile, so a tailored resume has facts to show.
async Task EnsureProfile()
{
    await page.GotoAsync(webUrl + "/profile");
    await page.GetByLabel("Full name").FillAsync("Aisha Rahman");
    var experience = page.GetByRole(AriaRole.Group, new() { Name = "Experience" });
    if (await experience.GetByLabel("Company").CountAsync() == 0)
    {
        await experience.GetByRole(AriaRole.Button, new() { Name = "Add" }).ClickAsync();
        await experience.GetByLabel("Title").FillAsync("Software Engineer");
        await experience.GetByLabel("Company").FillAsync("Initech");
        await experience.GetByLabel("Start (YYYY-MM)").FillAsync("2021-03");
        await experience.GetByLabel("End (YYYY-MM or Present)").FillAsync("Present");
        await experience.GetByLabel("Bullets (one per line)").FillAsync("Built REST APIs in C# and .NET");
    }

    await page.GetByRole(AriaRole.Button, new() { Name = "Save profile" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
    Note("Profile saved with a name and a role at Initech, so the tailored resume has facts to show.");
    await Shot("profile");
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

// Saves preferences and a saved search on Settings, then scans from the Jobs page. Discovery reads the fixture sites
// that launch.ps1 configures, never LinkedIn or JobStreet.
async Task SetUpAndScan()
{
    await page.GotoAsync(webUrl + "/settings");
    await page.GetByLabel("Companies to skip (comma-separated)").FillAsync("Globex");
    await page.GetByLabel("Minimum monthly salary").FillAsync("8000");
    await page.GetByRole(AriaRole.Button, new() { Name = "Save preferences" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Saved", new() { Exact = true })).ToBeVisibleAsync();
    Note("Preferences saved: skip Globex, minimum monthly salary 8000.");

    await page.GetByLabel("Keywords").FillAsync("Backend developer");
    await page.GetByRole(AriaRole.Button, new() { Name = "Add search" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Backend developer", new() { Exact = true }).First).ToBeVisibleAsync();
    Note("Saved search 'Backend developer' added for LinkedIn and JobStreet.");
    await Shot("settings");

    await ScanNow();
}

// On the Jobs page, waits until either the table or the empty message shows, so a slow first load isn't read as "no jobs".
async Task<bool> NoJobsYet()
{
    var table = page.GetByRole(AriaRole.Table);
    await Assertions.Expect(table.Or(page.GetByText("No jobs yet."))).ToBeVisibleAsync();
    return await table.CountAsync() == 0;
}

async Task ScanNow()
{
    await page.GetByRole(AriaRole.Link, new() { Name = "Jobs", Exact = true }).ClickAsync();
    await page.GetByRole(AriaRole.Button, new() { Name = "Scan now" }).ClickAsync();
    await Assertions.Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync("Scan queued");
    Note("Clicked 'Scan now': scan queued.");
}

// Scans the fixture sites and checks that screening stored the right status and reason for each job.
async Task Jobs()
{
    await SetUpAndScan();

    var rows = page.GetByRole(AriaRole.Row);
    await Assertions.Expect(rows).ToHaveCountAsync(6, new() { Timeout = 90_000 });
    await Assertions.Expect(page.GetByText("Last scan finished")).ToBeVisibleAsync(new() { Timeout = 90_000 });
    // Acme passes screening and then moves on to Scored once the fixture scorer has scored it.
    await Assertions.Expect(rows.Filter(new() { HasText = "Acme Sdn Bhd" })).ToContainTextAsync("Scored", new() { Timeout = 90_000 });
    await Assertions.Expect(rows.Filter(new() { HasText = "Globex Berhad" })).ToContainTextAsync("Excluded company: Globex");
    await Assertions.Expect(rows.Filter(new() { HasText = "Initech" })).ToContainTextAsync("Salary below MYR 8,000/month");
    Note($"Scan finished; header + 5 fixture jobs, screened as expected:\n{await page.GetByRole(AriaRole.Table).InnerTextAsync()}");
    await Shot("jobs");

    await page.GetByLabel("Status").SelectOptionAsync("Rejected");
    await Assertions.Expect(rows).ToHaveCountAsync(3);
    await Assertions.Expect(rows.Filter(new() { HasText = "Acme Sdn Bhd" })).ToHaveCountAsync(0);
    Note("Status filter 'Rejected' shows only the two rejected jobs.");
    await Shot("rejected");

    await page.GetByLabel("Status").SelectOptionAsync("Notified");
    await Assertions.Expect(page.GetByText("No notified jobs.")).ToBeVisibleAsync();
    Note("Status filter 'Notified' shows no jobs: this run has no bot token, so nothing is sent and Acme stays Scored.");
    await Shot("notified");

    // Pausing is a Telegram command, so the journey pauses through the same API the bot's flag lives behind.
    var pause = await page.APIRequest.PostAsync(webUrl + "/api/discovery/pause", new() { Headers = new Dictionary<string, string> { ["X-LeaveNow"] = "1" } });
    if (!pause.Ok)
    {
        throw new InvalidOperationException($"Pause returned {pause.Status}.");
    }

    await page.ReloadAsync();
    var scanning = page.GetByRole(AriaRole.Region, new() { Name = "Scanning" });
    await Assertions.Expect(scanning).ToContainTextAsync("Automatic scans are paused.");
    Note("After pausing, the Scanning bar says 'Automatic scans are paused.' and offers Resume.");
    await Shot("paused");

    await scanning.GetByRole(AriaRole.Button, new() { Name = "Resume" }).ClickAsync();
    await Assertions.Expect(scanning).ToContainTextAsync("Automatic scans are off.");
    await Assertions.Expect(scanning.GetByRole(AriaRole.Button, new() { Name = "Resume" })).ToHaveCountAsync(0);
    await page.ReloadAsync();
    await Assertions.Expect(scanning).ToContainTextAsync("Automatic scans are off.");
    Note("Clicked Resume: the pause is gone, also after a reload (automatic scans stay off in a verification run).");
    await Shot("resumed");
}

// Checks that every screened fixture job gets its recorded score, ranked best first, and that a score explains itself.
// Reuses the jobs journey's scan when it ran first in this launch; scans itself otherwise.
async Task Scoring()
{
    await page.GotoAsync(webUrl);
    await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
    if (await NoJobsYet())
    {
        await SetUpAndScan();
    }

    var rows = page.Locator("tbody > tr");
    var expected = new[] { ("Backend Developer", "83", "Scored"), ("Platform Engineer", "66", "Below threshold"), ("Data Analyst", "30", "Below threshold") };
    for (var i = 0; i < expected.Length; i++)
    {
        var (title, score, status) = expected[i];
        var row = rows.Nth(i);
        await Assertions.Expect(row).ToContainTextAsync(title, new() { Timeout = 90_000 });
        await Assertions.Expect(row.Locator("td").First).ToContainTextAsync(score);
        await Assertions.Expect(row).ToContainTextAsync(status);
    }
    await Assertions.Expect(rows).ToHaveCountAsync(5);
    Note($"Jobs sorted by score, best first (83 = 0.40*90 + 0.25*80 + 0.15*70 + 0.20*80 = 82.5 rounded; 66 likewise; 30 is a quick score):\n{await page.GetByRole(AriaRole.Table).InnerTextAsync()}");
    await Shot("ranked");

    await page.GetByLabel("Status").SelectOptionAsync("Scored");
    await Assertions.Expect(rows).ToHaveCountAsync(1);
    var acme = rows.Filter(new() { HasText = "Acme Sdn Bhd" });
    await Assertions.Expect(acme).ToContainTextAsync("Scored");
    Note("Status filter 'Scored' shows only the Acme job.");
    await Shot("scored");

    await acme.GetByRole(AriaRole.Button, new() { Name = "Why?" }).ClickAsync();
    var breakdown = page.GetByRole(AriaRole.Region, new() { Name = "Score breakdown for Backend Developer" });
    await Assertions.Expect(breakdown).ToContainTextAsync("Skills90");
    await Assertions.Expect(breakdown).ToContainTextAsync("Location and salary80");
    await Assertions.Expect(breakdown.GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
        ["C# and .NET REST APIs", "3+ years of backend work", "Based in Kuala Lumpur", "Kubernetes"]);
    await Assertions.Expect(acme.GetByRole(AriaRole.Button, new() { Name = "Hide" })).ToHaveAttributeAsync("aria-expanded", "true");
    Note($"Clicked 'Why?' on Acme; the breakdown opened in place:\n{await breakdown.InnerTextAsync()}");
    await Shot("breakdown");

    await page.GetByLabel("Status").SelectOptionAsync("Below threshold");
    await Assertions.Expect(rows).ToHaveCountAsync(2);
    var analyst = rows.Filter(new() { HasText = "Umbrella Sdn Bhd" });
    await analyst.GetByRole(AriaRole.Button, new() { Name = "Why?" }).ClickAsync();
    await Assertions.Expect(page.GetByText("Quick score 30")).ToBeVisibleAsync();
    Note("Status filter 'Below threshold' shows the two low scorers; the Data Analyst explains it stopped at its quick score.");
    await Shot("quick-only");
}

// Shows both sites in Settings, with JobStreet paused by the fixture CAPTCHA, and resumes it.
async Task Sites()
{
    await page.GotoAsync(webUrl + "/settings");
    var sites = page.GetByRole(AriaRole.Region, new() { Name = "Job sites" });
    var linkedIn = sites.GetByRole(AriaRole.Listitem, new() { Name = "LinkedIn" });
    var jobStreet = sites.GetByRole(AriaRole.Listitem, new() { Name = "JobStreet" });
    await Assertions.Expect(jobStreet).ToBeVisibleAsync();

    if (!(await jobStreet.InnerTextAsync()).Contains("Paused"))
    {
        Note("JobStreet isn't paused yet; scanning so the fixture CAPTCHA pauses it.");
        await page.GotoAsync(webUrl);
        await Assertions.Expect(page.GetByText("Loading…")).ToHaveCountAsync(0);
        if (await NoJobsYet())
        {
            await SetUpAndScan();
        }
        else
        {
            await ScanNow();
        }

        await page.GetByRole(AriaRole.Link, new() { Name = "Settings", Exact = true }).ClickAsync();
    }

    await Assertions.Expect(jobStreet).ToContainTextAsync("Paused: CAPTCHA", new() { Timeout = 90_000 });
    await Assertions.Expect(linkedIn).ToContainTextAsync("Active");
    await Assertions.Expect(linkedIn).ToContainTextAsync("Last scan");
    Note($"Job sites after the scan:\n{await sites.InnerTextAsync()}");
    await Shot("paused");

    await jobStreet.GetByRole(AriaRole.Button, new() { Name = "Resume" }).ClickAsync();
    await Assertions.Expect(jobStreet).ToContainTextAsync("Active");
    await page.ReloadAsync();
    await Assertions.Expect(jobStreet).ToContainTextAsync("Active");
    await Assertions.Expect(jobStreet.GetByRole(AriaRole.Button, new() { Name = "Resume" })).ToHaveCountAsync(0);
    Note("Clicked 'Resume' on JobStreet: it shows Active, also after a reload.");
    await Shot("resumed");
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
