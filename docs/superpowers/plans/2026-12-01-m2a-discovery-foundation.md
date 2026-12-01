# Milestone 2a: Discovery Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Everything in milestone 2 (discovery & screening) that doesn't need real LinkedIn or JobStreet HTML: the job lifecycle, dedupe, free screening, site pause rules and pacing, a single headed Chrome session, the scheduled discovery run, site login setup, the Jobs page, and a tool to capture and scrub real pages so milestone 2b can write the two site adapters from them.

**Architecture:** Pure rules live in `LeaveNow.Core`: status transitions as a table, dedupe keys, salary and required-years parsing, the screener, `SiteState` pause rules and a typed `DiscoveryPolicy` that holds every pacing and safety number. `LeaveNow.Infrastructure` adds the migration, one Playwright persistent context per browser job (`BrowserSession`), a `DiscoveryRunner` that walks sites → saved searches → pages → listings and saves after every step, Hangfire job classes on the single-worker `browser` queue, and a page capture + scrub tool. `IJobSite` is the seam: in this milestone the only implementation is `FixtureJobSite` (tests and verification runs); milestone 2b adds `LinkedInSite` and `JobStreetSite`. `LeaveNow.Api` exposes jobs, discovery, sites and a Development-only capture endpoint; the React app gets a real Jobs page and a Job sites section in Settings.

**Tech Stack:** .NET 10, ASP.NET Core minimal APIs, EF Core 10 + Npgsql (PostgreSQL 17), Hangfire 1.8.25 + Hangfire.PostgreSql 1.21.1, Microsoft.Playwright 1.65.1 (installed Chrome, `channel: "chrome"`), xUnit v2 + Testcontainers; React 19 + Vite + TypeScript, TanStack Query, Tailwind.

**Spec:** `docs/superpowers/specs/2026-11-30-leavenow-design.md` (§1 risk limits, §2, §3 `IJobSite`, §4 steps 1-2 and Rules, §5 `JobPosting` and `SiteState`, §7 failures, §8 testing, §10 item 2).

## Global Constraints

- Target `net10.0`. Microsoft packages stay on **10.0.x**; never add an 11.x Microsoft package. This milestone adds **no new NuGet packages** (Playwright, Hangfire and Npgsql are already referenced).
- PostgreSQL via `docker-compose.yml` on `127.0.0.1:5433` for the app; Testcontainers (`tests/Shared/TestPostgres.cs`) in tests. There is no SQLite. Docker Desktop must be running for the Infrastructure and Api test projects.
- Exactly **one** EF Core migration in this milestone (`AddDiscovery`, Task 2). Every mapped entity change happens in that task, because EF Core refuses to `Migrate()` while the model has changes no migration covers.
- Single user, localhost only. Every non-GET request under `/api` must carry header `X-LeaveNow: 1`, or the API returns 403.
- API JSON is camelCase with enums as strings. Validation failures return `Results.ValidationProblem` with camelCase field keys, built from `ValidationErrors`.
- Local files go under `Storage:DataDirectory` (default `data`, resolved against the API content root), which git ignores (`**/data/`): `browser-profile/`, `debug/`, `captures/`.
- Automated tests never touch LinkedIn, JobStreet, Claude or any network service, and never open a headed (visible) browser. The only browser tests (`BrowserSessionTests`) drive the installed Google Chrome **headless** against local files, so Chrome must be installed (the verify skill already needs it).
- Every Playwright job runs on the Hangfire `browser` queue (one worker), because Chrome locks the profile folder. Never bypass a CAPTCHA. Never store or type a site password.
- Time and randomness are injected (`TimeProvider`, `IRandom`, `IDelay`) so tests are deterministic.
- No new npm dependencies. The frontend is checked with `npm run build` and `npm run lint` (run in `web/`) plus the verify-skill journeys added in Tasks 11 and 12.
- Run all commands from the repository root unless a step says otherwise.
- Commit messages have **no** `Co-Authored-By` trailer and no Claude attribution of any kind. The user is the only author.

## Key decisions

- **`IJobSite.SearchAsync(search, pageNumber)`** takes a page number (the spec has `SearchAsync(SavedSearch)`), so the runner owns pacing and the 1-3 page limit in one place and adapters stay dumb. **`ApplyAsync` is not declared yet:** its parameter types (answer provider, tailored PDF, dry-run result) don't exist until milestone 6, and declaring it now would invent them.
- **Status changes go through `JobPosting.MoveTo`**, checked against the `JobStatusTransitions` table. Only `Discovered → Screened | Rejected` exists now; later milestones add rows.
- **Dedupe key** is an exact match on normalized title + company with legal suffixes (`Sdn Bhd`, `Berhad`, `(M)`, …) stripped, stored and indexed on the row. It also catches the same job on both sites. Predictable and indexable, unlike edit-distance matching.
- **Screen before opening the listing:** company, keyword and salary rules run on the results-page data first, so a rejected job costs no page load (fewer page loads, less ban risk). The full screen runs again after the listing is read.
- **Heuristics never reject on doubt:** no salary, another currency, hourly pay, or no years found means the rule passes. Salary text without a period counts as monthly, which can only make a yearly figure look higher.
- **Scheduling is a recurring "tick" plus a stored due time**, not a self-rescheduling delayed job: `RecurringJob.AddOrUpdate("discovery", …, "*/15 * * * *")` is idempotent by ID at every startup, the random 2-4 h gap lives in `ScanSchedule.NextScanAt`, a missed tick (PC asleep) just scans once on wake, and there is no job chain to break. The tick runs on the `browser` queue, so it never overlaps a scan or a login window.
- **One `BrowserSession` per Hangfire job (scoped)**: Chrome opens on first use and closes when the job ends, so the window is visible only while LeaveNow works, and a scan can't take over the login window (the login job holds the single browser worker until the user closes the window, 15 minutes at most).
- **Failure handling is per page load:** any exception from a site call counts as a failure (`SiteProblem.PageFailed` unless the adapter says `Captcha` or `LoggedOut`), saves a screenshot + HTML to `data/debug/`, and updates `SiteState`. A job whose listing failed stays `Discovered` and the next run finishes it; `Failed` is kept for applying.
- **`FixtureJobSite` lives in Infrastructure**, not only in tests: tests build it in code, and verification runs load it from `.claude/skills/verify-leavenow/fixtures/sites.json` (`Discovery:FixtureFile`), so the verify journeys drive the real app end to end without touching LinkedIn or JobStreet.
- **The capture tool is a Development-only API endpoint**, not a script: the capture job runs on the `browser` queue inside the API, so it uses the logged-in Chrome profile without fighting a running scan for the profile lock. It saves a raw copy (with screenshot) and a scrubbed copy, and refuses the scrubbed copy if any personal data survives.
- **Hangfire long polling** (`EnableLongPolling`) so **Scan now** and **Open login window** start at once instead of after the default 15 s queue poll, and a sliding invisibility timeout so a long scan is never handed to a second worker.

## File Structure

**Core** (`src/LeaveNow.Core`)
- `Text/WordText.cs`: case- and punctuation-insensitive whole-word matching.
- `Jobs/JobDedupe.cs`: title + company key.
- `Jobs/JobStatusTransitions.cs`: the allowed-transition table.
- `Jobs/JobPosting.cs` (modify): discovery fields, factory, `ApplyDetails`, guarded status changes, `ApplyScreening`.
- `Sites/SiteRecords.cs`: `JobSummary`, `SearchPage`, `JobDetails`.
- `Sites/SiteProblem.cs`, `Sites/SitePause.cs`, `Sites/SiteState.cs`, `Sites/IJobSite.cs`, `Sites/JobSites.cs`.
- `Screening/SalaryParser.cs`, `Screening/RequiredYearsParser.cs`, `Screening/ScreeningResult.cs`, `Screening/JobScreener.cs`.
- `Discovery/IRandom.cs`, `Discovery/DiscoveryPolicy.cs`, `Discovery/ScanSchedule.cs`.
- `Settings/SavedSearch.cs` (modify): `Includes(JobSource)`.

**Infrastructure** (`src/LeaveNow.Infrastructure`)
- `Persistence/LeaveNowDbContext.cs` (modify) + `Persistence/Migrations/*_AddDiscovery.cs` (generated).
- `Browser/IBrowserSession.cs`, `Browser/BrowserSession.cs`, `Browser/BrowserQueue.cs`, `Browser/BrowserJobs.cs`.
- `Options/BrowserOptions.cs`, `Options/DiscoveryOptions.cs`, `Options/CaptureOptions.cs`, `Options/PipelineOptions.cs` (modify).
- `Sites/FixtureJobSite.cs`.
- `Discovery/IDelay.cs`, `Discovery/SystemRandom.cs`, `Discovery/DiscoveryRunner.cs`, `Discovery/DiscoveryJobs.cs`.
- `Capture/CaptureKind.cs`, `Capture/CaptureScrubber.cs`, `Capture/CaptureStore.cs`, `Capture/CaptureJobs.cs`.
- `DependencyInjection.cs` (modify).

**Api** (`src/LeaveNow.Api`)
- `Program.cs` (modify), `appsettings.json` (modify).
- `Endpoints/JobEndpoints.cs`, `Endpoints/DiscoveryEndpoints.cs`, `Endpoints/SiteEndpoints.cs`, `Endpoints/CaptureEndpoints.cs`.

**Tests**
- `tests/Shared/FixedRandom.cs`, `tests/Shared/TestClock.cs` (linked into the projects that use them).
- `tests/LeaveNow.Core.Tests/`: `Text/WordTextTests.cs`, `Jobs/JobDedupeTests.cs`, `Jobs/JobPostingTests.cs` (replace), `Screening/SalaryParserTests.cs`, `Screening/RequiredYearsParserTests.cs`, `Screening/JobScreenerTests.cs`, `Sites/SiteStateTests.cs`, `Sites/JobSitesTests.cs`, `Discovery/DiscoveryPolicyTests.cs`, `Discovery/ScanScheduleTests.cs`, `Settings/SavedSearchTests.cs` (modify).
- `tests/LeaveNow.Infrastructure.Tests/`: `Persistence/DiscoveryPersistenceTests.cs`, `Persistence/LeaveNowDbContextTests.cs` (modify), `Browser/BrowserSessionTests.cs`, `Browser/BrowserJobsTests.cs`, `Sites/FixtureJobSiteTests.cs`, `Discovery/RecordingDelay.cs`, `Discovery/FakeBrowserSession.cs`, `Discovery/DiscoveryRunnerTests.cs`, `Discovery/DiscoveryJobsTests.cs`, `Discovery/BrowserQueueTests.cs`, `Capture/CaptureScrubberTests.cs`, `Capture/CaptureStoreTests.cs`.
- `tests/LeaveNow.Api.Tests/`: `ApiFactory.cs` (modify), `RecordingJobClient.cs`, `DiscoveryScheduleTests.cs`, `JobEndpointsTests.cs`, `DiscoveryAndSiteEndpointsTests.cs`, `CaptureEndpointsTests.cs`.

**Web** (`web/src`)
- `lib/api.ts` (modify), `lib/types.ts` (modify), `lib/endpoints.ts` (modify), `lib/format.ts`.
- `pages/JobsPage.tsx` (rewrite), `pages/settings/SitesSection.tsx`, `pages/SettingsPage.tsx` (modify).

**Verification and docs**
- `.claude/skills/verify-leavenow/fixtures/sites.json`, `scripts/launch.ps1` (modify), `scripts/drive.cs` (modify), `SKILL.md` (modify), `features/README.md` (rewrite), `features/jobs.md`, `features/job-sites.md`, `features/background-jobs.md` (modify).
- `README.md` (modify in Tasks 8, 10 and 13).

---

### Task 1: Text matching, dedupe key, salary and years parsers

**Files:**
- Create: `src/LeaveNow.Core/Text/WordText.cs`
- Create: `src/LeaveNow.Core/Jobs/JobDedupe.cs`
- Create: `src/LeaveNow.Core/Screening/SalaryParser.cs`
- Create: `src/LeaveNow.Core/Screening/RequiredYearsParser.cs`
- Test: `tests/LeaveNow.Core.Tests/Text/WordTextTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Jobs/JobDedupeTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Screening/SalaryParserTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Screening/RequiredYearsParserTests.cs`

**Data shape:** All pure functions over strings. A dedupe key is `"<normalized title>|<company key>"`, where normalized means lower-case words joined by single spaces, and the company key also drops trailing legal suffixes. A parsed salary is `SalaryRange(string Currency, decimal MinMonthly, decimal MaxMonthly)`, always monthly and whole. Required years is a plain `int?`: the highest minimum found, or null.

**Interfaces:**
- Consumes: nothing.
- Produces:
  - `LeaveNow.Core.Text.WordText.Normalize(string) : string` and `WordText.ContainsPhrase(string text, string phrase) : bool`
  - `LeaveNow.Core.Jobs.JobDedupe.Key(string title, string company) : string` and `JobDedupe.CompanyKey(string company) : string`
  - `LeaveNow.Core.Screening.SalaryRange` record (shape above)
  - `SalaryParser.ParseMonthly(string? text, string defaultCurrency) : SalaryRange?`
  - `RequiredYearsParser.Parse(string description) : int?` and `const int MaxPlausibleYears = 15`

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Core.Tests/Text/WordTextTests.cs`:

```csharp
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Tests.Text;

public class WordTextTests
{
    [Theory]
    [InlineData("  C# / .NET Developer!! ", "c# net developer")]
    [InlineData("Sdn. Bhd.", "sdn bhd")]
    [InlineData("", "")]
    public void Normalizes_case_punctuation_and_spacing(string input, string expected)
    {
        Assert.Equal(expected, WordText.Normalize(input));
    }

    [Theory]
    [InlineData("Senior Intern Coordinator", "intern", true)]
    [InlineData("International sales", "intern", false)]
    [InlineData("Must speak Mandarin.", "MANDARIN", true)]
    [InlineData("Work with C++ daily", "c++", true)]
    [InlineData("anything", "", false)]
    public void Matches_whole_words_only(string text, string phrase, bool expected)
    {
        Assert.Equal(expected, WordText.ContainsPhrase(text, phrase));
    }
}
```

`tests/LeaveNow.Core.Tests/Jobs/JobDedupeTests.cs`:

```csharp
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Tests.Jobs;

public class JobDedupeTests
{
    [Theory]
    [InlineData("Senior .NET Developer", "Acme Sdn Bhd", "SENIOR .NET DEVELOPER ", "ACME (M) SDN. BHD.")]
    [InlineData("Backend Engineer (C#)", "Globex Berhad", "Backend Engineer - C#", "Globex")]
    [InlineData("Data Analyst", "Initech Pte. Ltd.", "Data  Analyst", "initech")]
    public void The_same_job_formatted_differently_gets_the_same_key(string title1, string company1, string title2, string company2)
    {
        Assert.Equal(JobDedupe.Key(title1, company1), JobDedupe.Key(title2, company2));
    }

    [Fact]
    public void Different_titles_at_the_same_company_get_different_keys()
    {
        Assert.NotEqual(JobDedupe.Key("Senior .NET Developer", "Acme"), JobDedupe.Key("Junior .NET Developer", "Acme"));
    }

    [Fact]
    public void Key_is_title_and_company_separated_by_a_bar()
    {
        Assert.Equal("software engineer c#|globex", JobDedupe.Key("Software Engineer (C#)", "Globex Berhad"));
    }

    [Theory]
    [InlineData("Acme Sdn. Bhd.", "acme")]
    [InlineData("ACME (M) SDN BHD", "acme")]
    [InlineData("Globex Berhad", "globex")]
    [InlineData("Inc", "inc")]
    public void Company_key_drops_legal_suffixes_but_never_the_last_word(string company, string expected)
    {
        Assert.Equal(expected, JobDedupe.CompanyKey(company));
    }
}
```

`tests/LeaveNow.Core.Tests/Screening/SalaryParserTests.cs`:

```csharp
using LeaveNow.Core.Screening;

namespace LeaveNow.Core.Tests.Screening;

public class SalaryParserTests
{
    [Theory]
    [InlineData("MYR 8,000 - 10,000 per month", "MYR", 8000, 10000)]
    [InlineData("RM8k-10k", "MYR", 8000, 10000)]
    [InlineData("RM 120,000 per year", "MYR", 10000, 10000)]
    [InlineData("RM 96,000 - 120,000 annually", "MYR", 8000, 10000)]
    [InlineData("RM 5,500 – RM 7,000 per month", "MYR", 5500, 7000)]
    [InlineData("Up to RM 9,000", "MYR", 9000, 9000)]
    [InlineData("From MYR 7.5k /mth", "MYR", 7500, 7500)]
    [InlineData("USD 4,000 - 5,000 a month", "USD", 4000, 5000)]
    [InlineData("8,000 - 9,000", "MYR", 8000, 9000)]
    public void Reads_a_monthly_range_from_common_salary_formats(string text, string currency, int min, int max)
    {
        Assert.Equal(new SalaryRange(currency, min, max), SalaryParser.ParseMonthly(text, "MYR"));
    }

    [Theory]
    [InlineData("RM 25 per hour")]
    [InlineData("RM 300 daily")]
    [InlineData("Competitive")]
    [InlineData("")]
    public void Returns_null_when_the_salary_is_unclear(string text)
    {
        Assert.Null(SalaryParser.ParseMonthly(text, "MYR"));
    }
}
```

`tests/LeaveNow.Core.Tests/Screening/RequiredYearsParserTests.cs`:

```csharp
using LeaveNow.Core.Screening;

namespace LeaveNow.Core.Tests.Screening;

public class RequiredYearsParserTests
{
    [Theory]
    [InlineData("3+ years of experience in C#", 3)]
    [InlineData("At least 5 years experience with React", 5)]
    [InlineData("5-7 years of relevant experience", 5)]
    [InlineData("5 – 8 years of experience", 5)]
    [InlineData("Minimum 3 yrs working experience. Degree in CS.", 3)]
    [InlineData("Candidate must possess at least 2 years of working experience in the related field. 1 year contract.", 2)]
    [InlineData("Requires 3+ years of C# experience and 6 years total experience", 6)]
    [InlineData("Sekurang-kurangnya 4 tahun pengalaman", 4)]
    [InlineData("Established for 20 years, we are a leading firm.", null)]
    [InlineData("This is a 1 year contract role.", null)]
    [InlineData("Over 25 years of experience serving clients", null)]
    [InlineData("Fresh graduates are welcome to apply", null)]
    public void Finds_the_minimum_years_of_experience_asked_for(string description, int? expected)
    {
        Assert.Equal(expected, RequiredYearsParser.Parse(description));
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: build FAILS with errors such as "The type or namespace name 'Text' does not exist in the namespace 'LeaveNow.Core'" and "The type or namespace name 'Screening' does not exist in the namespace 'LeaveNow.Core'".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Core/Text/WordText.cs`:

```csharp
using System.Text;

namespace LeaveNow.Core.Text;

/// <summary>Case- and punctuation-insensitive word matching for company names and keywords.</summary>
public static class WordText
{
    /// <summary>Lower-case words separated by single spaces. '#' and '+' count as letters so "C#" and "C++" survive.</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            builder.Append(char.IsLetterOrDigit(c) || c is '#' or '+' ? c : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>True when <paramref name="phrase"/> appears in <paramref name="text"/> as whole words: "intern" matches "Senior Intern" but not "International".</summary>
    public static bool ContainsPhrase(string text, string phrase)
    {
        var needle = Normalize(phrase);
        return needle.Length > 0 && $" {Normalize(text)} ".Contains($" {needle} ", StringComparison.Ordinal);
    }
}
```

`src/LeaveNow.Core/Jobs/JobDedupe.cs`:

```csharp
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Jobs;

/// <summary>
/// The "same job" key: normalized title plus company without legal suffixes. A repost under a new ID, or the same
/// job on both sites, gets the same key. It's an exact match on the normalized text, so it's predictable and indexable.
/// </summary>
public static class JobDedupe
{
    private static readonly HashSet<string> LegalSuffixes = ["sdn", "bhd", "berhad", "pte", "ltd", "limited", "inc", "llc", "plc", "corp", "co", "m"];

    public static string Key(string title, string company) => $"{WordText.Normalize(title)}|{CompanyKey(company)}";

    /// <summary>"ACME (M) Sdn. Bhd." becomes "acme". Never strips the last word, so a company called "Inc" stays "inc".</summary>
    public static string CompanyKey(string company)
    {
        var words = WordText.Normalize(company).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && LegalSuffixes.Contains(words[^1]))
        {
            words.RemoveAt(words.Count - 1);
        }

        return string.Join(' ', words);
    }
}
```

`src/LeaveNow.Core/Screening/SalaryParser.cs`:

```csharp
using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Screening;

/// <summary>A monthly salary range in one currency.</summary>
public sealed record SalaryRange(string Currency, decimal MinMonthly, decimal MaxMonthly);

/// <summary>
/// Reads the salary text a listing shows. A heuristic: when the text is unclear (hourly or daily pay, no number) it
/// returns null, and screening never rejects on an unknown salary. Text without a period counts as monthly, the usual
/// case in Malaysia; if it was really yearly the figure only looks higher, so it can't cause a wrong rejection.
/// </summary>
public static partial class SalaryParser
{
    private static readonly string[] OtherCurrencies = ["usd", "sgd", "eur", "gbp", "aud", "idr", "php", "thb", "inr", "cny", "hkd", "jpy"];

    public static SalaryRange? ParseMonthly(string? text, string defaultCurrency)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lower = text.ToLowerInvariant();
        if (UnsupportedPeriod().IsMatch(lower))
        {
            return null;
        }

        var amounts = Amount().Matches(lower).Select(ParseAmount).ToList();
        if (amounts.Count == 0)
        {
            return null;
        }

        // "RM 8 - 10k": a "k" on one number applies to the small numbers next to it.
        if (amounts.Any(amount => amount.Thousands))
        {
            amounts = amounts.Select(amount => amount.Thousands || amount.Value >= 1000 ? amount : amount with { Value = amount.Value * 1000 }).ToList();
        }

        var min = amounts[0].Value;
        var max = amounts.Count > 1 ? amounts[1].Value : min;
        if (max < min)
        {
            (min, max) = (max, min);
        }

        if (Yearly().IsMatch(lower))
        {
            min /= 12;
            max /= 12;
        }

        return new SalaryRange(Currency(lower, defaultCurrency), Math.Round(min), Math.Round(max));
    }

    private static ParsedAmount ParseAmount(Match match)
    {
        var value = decimal.Parse(match.Groups["number"].Value.Replace(",", ""), CultureInfo.InvariantCulture);
        var thousands = match.Groups["k"].Success;
        return new ParsedAmount(thousands ? value * 1000 : value, thousands);
    }

    private static string Currency(string lower, string defaultCurrency)
    {
        if (Ringgit().IsMatch(lower))
        {
            return "MYR";
        }

        foreach (var code in OtherCurrencies)
        {
            if (Regex.IsMatch(lower, $@"\b{code}\b"))
            {
                return code.ToUpperInvariant();
            }
        }

        return defaultCurrency;
    }

    private readonly record struct ParsedAmount(decimal Value, bool Thousands);

    [GeneratedRegex(@"(?<number>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)\s*(?<k>k\b)?")]
    private static partial Regex Amount();

    [GeneratedRegex(@"\b(?:rm|myr)")]
    private static partial Regex Ringgit();

    [GeneratedRegex(@"\b(?:year|yearly|annum|annual|annually|p\.a|yr)\b")]
    private static partial Regex Yearly();

    [GeneratedRegex(@"\b(?:hour|hourly|hr|day|daily|week|weekly)\b")]
    private static partial Regex UnsupportedPeriod();
}
```

`src/LeaveNow.Core/Screening/RequiredYearsParser.cs`:

```csharp
using System.Globalization;
using System.Text.RegularExpressions;

namespace LeaveNow.Core.Screening;

/// <summary>
/// Finds the minimum years of experience a job description asks for. A heuristic: it only counts a number of years in
/// a sentence that mentions experience, takes the lower end of a range ("5-7 years" is 5), takes the highest such
/// minimum when several appear, and ignores anything above <see cref="MaxPlausibleYears"/> (usually company history,
/// not a requirement). Returns null when it finds nothing, and screening never rejects on null.
/// </summary>
public static partial class RequiredYearsParser
{
    public const int MaxPlausibleYears = 15;

    public static int? Parse(string description)
    {
        int? required = null;
        foreach (var sentence in SentenceBreak().Split(description))
        {
            if (!Experience().IsMatch(sentence))
            {
                continue;
            }

            foreach (Match match in Years().Matches(sentence))
            {
                var years = int.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture);
                if (years <= MaxPlausibleYears && years > (required ?? -1))
                {
                    required = years;
                }
            }
        }

        return required;
    }

    [GeneratedRegex(@"[\r\n;•]+|(?<=[a-z\)])\.\s+(?=[A-Z])")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"\b(?:experienced?|exp|pengalaman)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Experience();

    [GeneratedRegex(@"(?<!\d)(?<min>\d{1,2})\s*(?:\+|plus)?\s*(?:(?:-|–|to)\s*\d{1,2}\s*\+?\s*)?(?:years?|yrs?|tahun)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Years();
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: `Passed!  - Failed: 0, Passed: 67` (25 existing + 8 word text + 9 dedupe + 13 salary + 12 years).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Core tests/LeaveNow.Core.Tests
git commit -m "Add word matching, dedupe keys and salary and years parsing"
```

---

### Task 2: Discovery data model and migration

**Files:**
- Create: `src/LeaveNow.Core/Sites/SiteRecords.cs`
- Create: `src/LeaveNow.Core/Jobs/JobStatusTransitions.cs`
- Modify: `src/LeaveNow.Core/Jobs/JobPosting.cs` (replace)
- Create: `src/LeaveNow.Core/Sites/SiteProblem.cs`
- Create: `src/LeaveNow.Core/Sites/SitePause.cs`
- Create: `src/LeaveNow.Core/Sites/SiteState.cs`
- Create: `src/LeaveNow.Core/Discovery/IRandom.cs`
- Create: `src/LeaveNow.Core/Discovery/DiscoveryPolicy.cs`
- Create: `src/LeaveNow.Core/Discovery/ScanSchedule.cs`
- Modify: `src/LeaveNow.Infrastructure/Persistence/LeaveNowDbContext.cs` (replace)
- Generated: `src/LeaveNow.Infrastructure/Persistence/Migrations/<timestamp>_AddDiscovery.cs` (+ designer and updated model snapshot)
- Create: `tests/Shared/FixedRandom.cs`
- Modify: `tests/LeaveNow.Core.Tests/LeaveNow.Core.Tests.csproj` (link `FixedRandom.cs`)
- Test: `tests/LeaveNow.Core.Tests/Jobs/JobPostingTests.cs` (replace)
- Test: `tests/LeaveNow.Core.Tests/Sites/SiteStateTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Discovery/DiscoveryPolicyTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Discovery/ScanScheduleTests.cs`
- Test: `tests/LeaveNow.Infrastructure.Tests/Persistence/DiscoveryPersistenceTests.cs`
- Modify: `tests/LeaveNow.Infrastructure.Tests/Persistence/LeaveNowDbContextTests.cs` (the status setter is now private)

**Data shape:**
- `JobPosting` gains `SalaryText?`, `PostedAt?`, `SavedSearchId?` (FK to `SavedSearches`, set to null when the search is deleted), `RejectReason?` (private set), `DedupeKey` (indexed with `DiscoveredAt`) and `DetailsFetchedAt?` (null until the listing page was read). `Status` gets a private setter; `JobStatusTransitions` is a `JobStatus → JobStatus[]` table.
- A results-page row is `JobSummary(ExternalId, Title, Company, Location?, Url, SalaryText?, PostedAt?)`; a page is `SearchPage(IReadOnlyList<JobSummary> Jobs, bool HasNextPage)`; a listing is `JobDetails(Description, ApplyType, SalaryText? = null, Location? = null)`.
- `SiteProblem { Captcha, LoggedOut, PageFailed }` is what an adapter (or the runner, for any other exception) reports, carried by `SiteProblemException`. `SitePauseReason { Captcha, LoggedOut, RepeatedFailures }` and `PauseRule(SitePauseReason Reason, int AfterFailures, TimeSpan? Duration)`; `Duration` null means "until the user resumes it".
- `SiteState` (table `SiteStates`, key `Site`, one seeded row per `JobSource`): `PauseReason?`, `PausedUntil?`, `ConsecutiveFailures`, `LastError?`, `LastScanAt?`, `DryRunOnly = true`. Paused means `PauseReason != null && (PausedUntil == null || PausedUntil > now)`. Every field except `Site` and `DryRunOnly` changes only through methods.
- `DiscoveryPolicy` (immutable record, bound later from `Discovery:Policy`): 1-3 result pages, 15 new listings per site per run, 5-15 s page delay, 2-4 h scan interval, 30-day repost window, 24 h CAPTCHA pause, 3 failures before pause. `PauseRuleFor(SiteProblem)` is the problem → rule table.
- `ScanSchedule` (table `ScanSchedules`, one seeded row, Id 1): `NextScanAt?`, `LastStartedAt?`, `LastFinishedAt?`; due when `NextScanAt` is null or past.

**Interfaces:**
- Consumes: `JobSource`, `JobStatus`, `ApplyType` (scaffold), `JobDedupe.Key` (Task 1), `SavedSearch` (M1).
- Produces:
  - `LeaveNow.Core.Sites.JobSummary`, `SearchPage`, `JobDetails` records (shapes above)
  - `JobStatusTransitions.CanMove(JobStatus from, JobStatus to) : bool`
  - `JobPosting.Discover(JobSource source, JobSummary summary, int savedSearchId, DateTimeOffset now) : JobPosting`, `void ApplyDetails(JobDetails details, DateTimeOffset now)`, `void MoveTo(JobStatus next)` (throws `InvalidOperationException` on a move the table doesn't allow), `void Reject(string reason)`
  - `SiteProblemException(SiteProblem problem, string message, Exception? innerException = null)` with `SiteProblem Problem`
  - `SiteState` methods: `bool IsPaused(DateTimeOffset now)`, `bool TryBeginScan(DateTimeOffset now)`, `void RecordSuccess()`, `void RecordProblem(SiteProblem problem, string detail, DateTimeOffset now, DiscoveryPolicy policy)`, `void MarkScanned(DateTimeOffset now)`, `void Resume()`
  - `interface IRandom { double NextDouble(); }`
  - `DiscoveryPolicy` properties `MinResultPages, MaxResultPages, MaxNewJobsPerSiteRun, MinPageDelay, MaxPageDelay, MinScanInterval, MaxScanInterval, RepostWindow, CaptchaPause, FailuresBeforePause`; methods `int PagesToRead(IRandom)`, `TimeSpan NextPageDelay(IRandom)`, `TimeSpan NextScanDelay(IRandom)`, `PauseRule PauseRuleFor(SiteProblem)`
  - `ScanSchedule { const int SingletonId = 1; int Id; DateTimeOffset? NextScanAt, LastStartedAt, LastFinishedAt; bool IsDue(DateTimeOffset now); void Started(DateTimeOffset now); void Finished(DateTimeOffset now, TimeSpan untilNext) }`
  - `LeaveNowDbContext.SiteStates : DbSet<SiteState>`, `.ScanSchedules : DbSet<ScanSchedule>`
  - Test helper `LeaveNow.Tests.FixedRandom(double value) : IRandom`

- [ ] **Step 1: Write the test helper and failing tests**

`tests/Shared/FixedRandom.cs`:

```csharp
using LeaveNow.Core.Discovery;

namespace LeaveNow.Tests;

/// <summary>Returns the same value every time, so pacing decisions are predictable in tests.</summary>
public sealed class FixedRandom(double value) : IRandom
{
    public double NextDouble() => value;
}
```

In `tests/LeaveNow.Core.Tests/LeaveNow.Core.Tests.csproj`, add before `</Project>`:

```xml
  <ItemGroup>
    <Compile Include="..\Shared\FixedRandom.cs" Link="FixedRandom.cs" />
  </ItemGroup>
```

Replace `tests/LeaveNow.Core.Tests/Jobs/JobPostingTests.cs` with:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Jobs;

public class JobPostingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static JobSummary Listing() => new(
        "li-1", "Backend Developer", "Acme Sdn Bhd", "Kuala Lumpur", "https://www.linkedin.com/jobs/view/1",
        "RM 8,000 - 9,000 per month", Now.AddDays(-2));

    private static JobPosting Discovered() => JobPosting.Discover(JobSource.LinkedIn, Listing(), savedSearchId: 7, Now);

    [Fact]
    public void New_job_starts_as_discovered_with_no_score()
    {
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://example.com/1" };

        Assert.Equal(JobStatus.Discovered, job.Status);
        Assert.Null(job.Score);
    }

    [Fact]
    public void Discover_copies_the_listing_and_computes_the_dedupe_key()
    {
        var job = Discovered();

        Assert.Equal(JobSource.LinkedIn, job.Source);
        Assert.Equal("li-1", job.ExternalId);
        Assert.Equal("Backend Developer", job.Title);
        Assert.Equal("Acme Sdn Bhd", job.Company);
        Assert.Equal("Kuala Lumpur", job.Location);
        Assert.Equal("https://www.linkedin.com/jobs/view/1", job.Url);
        Assert.Equal("RM 8,000 - 9,000 per month", job.SalaryText);
        Assert.Equal(Now.AddDays(-2), job.PostedAt);
        Assert.Equal(7, job.SavedSearchId);
        Assert.Equal("backend developer|acme", job.DedupeKey);
        Assert.Equal(Now, job.DiscoveredAt);
        Assert.Equal(JobStatus.Discovered, job.Status);
        Assert.Null(job.DetailsFetchedAt);
    }

    [Fact]
    public void ApplyDetails_fills_the_listing_and_keeps_the_results_page_salary_when_the_listing_has_none()
    {
        var job = Discovered();

        job.ApplyDetails(new JobDetails("Build APIs.", ApplyType.InSite), Now.AddMinutes(1));

        Assert.Equal("Build APIs.", job.Description);
        Assert.Equal(ApplyType.InSite, job.ApplyType);
        Assert.Equal("RM 8,000 - 9,000 per month", job.SalaryText);
        Assert.Equal("Kuala Lumpur", job.Location);
        Assert.Equal(Now.AddMinutes(1), job.DetailsFetchedAt);
    }

    [Theory]
    [InlineData(JobStatus.Screened)]
    [InlineData(JobStatus.Rejected)]
    public void A_discovered_job_can_be_screened_or_rejected(JobStatus next)
    {
        var job = Discovered();

        job.MoveTo(next);

        Assert.Equal(next, job.Status);
    }

    [Theory]
    [InlineData(JobStatus.Discovered)]
    [InlineData(JobStatus.Scored)]
    [InlineData(JobStatus.Applied)]
    public void Other_moves_from_discovered_are_refused(JobStatus next)
    {
        var job = Discovered();

        Assert.Throws<InvalidOperationException>(() => job.MoveTo(next));
        Assert.Equal(JobStatus.Discovered, job.Status);
    }

    [Fact]
    public void Reject_stores_the_reason()
    {
        var job = Discovered();

        job.Reject("Excluded company: Acme");

        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Excluded company: Acme", job.RejectReason);
    }

    [Fact]
    public void A_screened_job_cannot_be_rejected_by_screening_again()
    {
        var job = Discovered();
        job.MoveTo(JobStatus.Screened);

        Assert.Throws<InvalidOperationException>(() => job.Reject("Banned keyword: Mandarin"));
        Assert.Null(job.RejectReason);
    }
}
```

`tests/LeaveNow.Core.Tests/Sites/SiteStateTests.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Sites;

public class SiteStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DiscoveryPolicy Policy = new();

    [Fact]
    public void A_new_site_is_active_and_dry_run_only()
    {
        var state = new SiteState { Site = JobSource.LinkedIn };

        Assert.False(state.IsPaused(Now));
        Assert.True(state.DryRunOnly);
    }

    [Fact]
    public void A_captcha_pauses_the_site_for_24_hours()
    {
        var state = new SiteState();

        state.RecordProblem(SiteProblem.Captcha, "Unusual activity detected", Now, Policy);

        Assert.Equal(SitePauseReason.Captcha, state.PauseReason);
        Assert.True(state.IsPaused(Now.AddHours(23)));
        Assert.False(state.IsPaused(Now.AddHours(24)));
    }

    [Fact]
    public void Being_logged_out_pauses_the_site_until_it_is_resumed()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.LoggedOut, "Login page shown", Now, Policy);

        Assert.True(state.IsPaused(Now.AddDays(365)));

        state.Resume();

        Assert.False(state.IsPaused(Now));
        Assert.Null(state.PauseReason);
    }

    [Fact]
    public void Three_page_failures_in_a_row_pause_the_site()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);

        Assert.False(state.IsPaused(Now));

        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);

        Assert.Equal(SitePauseReason.RepeatedFailures, state.PauseReason);
        Assert.True(state.IsPaused(Now.AddDays(30)));
    }

    [Fact]
    public void A_success_resets_the_failure_count()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);

        state.RecordSuccess();
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);

        Assert.False(state.IsPaused(Now));
        Assert.Equal(2, state.ConsecutiveFailures);
    }

    [Fact]
    public void A_problem_is_kept_as_the_last_error()
    {
        var state = new SiteState();

        state.RecordProblem(SiteProblem.PageFailed, "Timeout 30000ms exceeded", Now, Policy);

        Assert.Equal("PageFailed: Timeout 30000ms exceeded", state.LastError);
        Assert.Equal(1, state.ConsecutiveFailures);
    }

    [Fact]
    public void A_scan_cannot_begin_while_paused_and_clears_an_expired_pause()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.Captcha, "Unusual activity detected", Now, Policy);

        Assert.False(state.TryBeginScan(Now.AddHours(1)));
        Assert.True(state.TryBeginScan(Now.AddHours(25)));
        Assert.Null(state.PauseReason);
        Assert.Null(state.PausedUntil);
        Assert.Equal(0, state.ConsecutiveFailures);
    }
}
```

`tests/LeaveNow.Core.Tests/Discovery/DiscoveryPolicyTests.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Sites;
using LeaveNow.Tests;

namespace LeaveNow.Core.Tests.Discovery;

public class DiscoveryPolicyTests
{
    private static readonly DiscoveryPolicy Policy = new();

    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(0.5, 2)]
    [InlineData(0.999, 3)]
    public void Reads_one_to_three_result_pages(double random, int pages)
    {
        Assert.Equal(pages, Policy.PagesToRead(new FixedRandom(random)));
    }

    [Theory]
    [InlineData(0.0, 5)]
    [InlineData(0.5, 10)]
    public void Pauses_5_to_15_seconds_before_a_page_load(double random, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), Policy.NextPageDelay(new FixedRandom(random)));
    }

    [Fact]
    public void Scans_again_2_to_4_hours_later()
    {
        Assert.Equal(TimeSpan.FromHours(3), Policy.NextScanDelay(new FixedRandom(0.5)));
    }

    [Fact]
    public void Pause_rules_follow_the_design()
    {
        Assert.Equal(new PauseRule(SitePauseReason.Captcha, 1, TimeSpan.FromHours(24)), Policy.PauseRuleFor(SiteProblem.Captcha));
        Assert.Equal(new PauseRule(SitePauseReason.LoggedOut, 1, null), Policy.PauseRuleFor(SiteProblem.LoggedOut));
        Assert.Equal(new PauseRule(SitePauseReason.RepeatedFailures, 3, null), Policy.PauseRuleFor(SiteProblem.PageFailed));
    }
}
```

`tests/LeaveNow.Core.Tests/Discovery/ScanScheduleTests.cs`:

```csharp
using LeaveNow.Core.Discovery;

namespace LeaveNow.Core.Tests.Discovery;

public class ScanScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_schedule_is_due_at_once()
    {
        Assert.True(new ScanSchedule().IsDue(Now));
    }

    [Fact]
    public void After_a_scan_the_next_one_is_due_after_the_interval()
    {
        var schedule = new ScanSchedule();

        schedule.Started(Now);
        schedule.Finished(Now.AddMinutes(10), TimeSpan.FromHours(3));

        Assert.Equal(Now, schedule.LastStartedAt);
        Assert.Equal(Now.AddMinutes(10), schedule.LastFinishedAt);
        Assert.Equal(Now.AddMinutes(10).AddHours(3), schedule.NextScanAt);
        Assert.False(schedule.IsDue(Now.AddHours(3)));
        Assert.True(schedule.IsDue(Now.AddMinutes(10).AddHours(3)));
    }
}
```

`tests/LeaveNow.Infrastructure.Tests/Persistence/DiscoveryPersistenceTests.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class DiscoveryPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<SavedSearch> AddSearchAsync()
    {
        await using var db = _db.Create();
        var search = new SavedSearch { Keywords = "Backend" };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();
        return search;
    }

    [Fact]
    public async Task Both_sites_start_active_and_dry_run_only()
    {
        await using var db = _db.Create();

        var states = await db.SiteStates.ToListAsync();

        Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], states.Select(s => s.Site).Order());
        Assert.All(states, state =>
        {
            Assert.False(state.IsPaused(Now));
            Assert.True(state.DryRunOnly);
            Assert.Equal(0, state.ConsecutiveFailures);
        });
    }

    [Fact]
    public async Task A_site_pause_round_trips()
    {
        await using (var db = _db.Create())
        {
            var linkedIn = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedIn.RecordProblem(SiteProblem.Captcha, "Unusual activity", Now, new DiscoveryPolicy());
            linkedIn.MarkScanned(Now);
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);

        Assert.Equal(SitePauseReason.Captcha, saved.PauseReason);
        Assert.Equal(Now.AddHours(24), saved.PausedUntil);
        Assert.Equal(1, saved.ConsecutiveFailures);
        Assert.Equal("Captcha: Unusual activity", saved.LastError);
        Assert.Equal(Now, saved.LastScanAt);
    }

    [Fact]
    public async Task The_scan_schedule_row_exists_and_round_trips()
    {
        await using (var db = _db.Create())
        {
            var schedule = await db.ScanSchedules.SingleAsync();
            Assert.True(schedule.IsDue(Now));
            schedule.Started(Now);
            schedule.Finished(Now.AddMinutes(5), TimeSpan.FromHours(3));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.ScanSchedules.SingleAsync();

        Assert.Equal(ScanSchedule.SingletonId, saved.Id);
        Assert.Equal(Now, saved.LastStartedAt);
        Assert.Equal(Now.AddMinutes(5).AddHours(3), saved.NextScanAt);
    }

    [Fact]
    public async Task A_rejected_job_round_trips_with_its_discovery_fields()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            var job = JobPosting.Discover(
                JobSource.JobStreet,
                new JobSummary("js-1", "Backend Developer", "Acme Sdn Bhd", "Penang", "https://my.jobstreet.com/job/1", "RM 8,000 - 9,000 per month", Now.AddDays(-1)),
                search.Id,
                Now);
            job.ApplyDetails(new JobDetails("Build APIs.", ApplyType.External), Now.AddMinutes(1));
            job.Reject("Excluded company: Acme");
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Jobs.SingleAsync();

        Assert.Equal(JobStatus.Rejected, saved.Status);
        Assert.Equal("Excluded company: Acme", saved.RejectReason);
        Assert.Equal("RM 8,000 - 9,000 per month", saved.SalaryText);
        Assert.Equal(Now.AddDays(-1), saved.PostedAt);
        Assert.Equal(search.Id, saved.SavedSearchId);
        Assert.Equal("backend developer|acme", saved.DedupeKey);
        Assert.Equal(Now.AddMinutes(1), saved.DetailsFetchedAt);
        Assert.Equal(ApplyType.External, saved.ApplyType);
    }

    [Fact]
    public async Task Deleting_a_saved_search_keeps_its_jobs()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            db.Jobs.Add(JobPosting.Discover(
                JobSource.LinkedIn,
                new JobSummary("li-1", "Backend Developer", "Acme", null, "https://www.linkedin.com/jobs/view/1", null, null),
                search.Id,
                Now));
            await db.SaveChangesAsync();
        }

        await using (var db = _db.Create())
        {
            await db.SavedSearches.Where(s => s.Id == search.Id).ExecuteDeleteAsync();
        }

        await using var fresh = _db.Create();
        Assert.Null((await fresh.Jobs.SingleAsync()).SavedSearchId);
    }
}
```

In `tests/LeaveNow.Infrastructure.Tests/Persistence/LeaveNowDbContextTests.cs`, in `Round_trips_status_and_discovered_at`, replace

```csharp
            job.Status = JobStatus.Scored;
```

with

```csharp
            job.MoveTo(JobStatus.Screened);
```

and replace

```csharp
        Assert.Equal(JobStatus.Scored, saved.Status);
```

with

```csharp
        Assert.Equal(JobStatus.Screened, saved.Status);
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: build FAILS with errors such as "'JobPosting' does not contain a definition for 'Discover'" and "The type or namespace name 'Discovery' does not exist in the namespace 'LeaveNow.Core'".

- [ ] **Step 3: Write the Core types**

`src/LeaveNow.Core/Sites/SiteRecords.cs`:

```csharp
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

/// <summary>One row on a search results page.</summary>
public sealed record JobSummary(
    string ExternalId,
    string Title,
    string Company,
    string? Location,
    string Url,
    string? SalaryText,
    DateTimeOffset? PostedAt);

/// <summary>One page of search results.</summary>
public sealed record SearchPage(IReadOnlyList<JobSummary> Jobs, bool HasNextPage);

/// <summary>What the listing page adds. A null field means the page didn't show it.</summary>
public sealed record JobDetails(string Description, ApplyType ApplyType, string? SalaryText = null, string? Location = null);
```

`src/LeaveNow.Core/Jobs/JobStatusTransitions.cs`:

```csharp
namespace LeaveNow.Core.Jobs;

/// <summary>Every status change the pipeline allows (design §4). Later milestones add rows here, not checks elsewhere.</summary>
public static class JobStatusTransitions
{
    private static readonly IReadOnlyDictionary<JobStatus, JobStatus[]> Allowed = new Dictionary<JobStatus, JobStatus[]>
    {
        [JobStatus.Discovered] = [JobStatus.Screened, JobStatus.Rejected],
    };

    public static bool CanMove(JobStatus from, JobStatus to) =>
        Allowed.TryGetValue(from, out var next) && next.Contains(to);
}
```

Replace `src/LeaveNow.Core/Jobs/JobPosting.cs` with:

```csharp
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Jobs;

public class JobPosting
{
    public int Id { get; set; }
    public JobSource Source { get; set; }
    /// <summary>The site's own job ID. Unique together with <see cref="Source"/>.</summary>
    public required string ExternalId { get; set; }
    public required string Title { get; set; }
    public required string Company { get; set; }
    public string? Location { get; set; }
    public required string Url { get; set; }
    /// <summary>Salary exactly as the site shows it, or null when the listing shows none.</summary>
    public string? SalaryText { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string Description { get; set; } = "";
    public ApplyType ApplyType { get; set; }

    /// <summary>Changes only through <see cref="MoveTo"/>, so every change follows <see cref="JobStatusTransitions"/>.</summary>
    public JobStatus Status { get; private set; } = JobStatus.Discovered;
    /// <summary>Why screening rejected the job. Null unless <see cref="Status"/> is Rejected.</summary>
    public string? RejectReason { get; private set; }
    public int? Score { get; set; }
    /// <summary>The saved search that found the job; null once that search is deleted.</summary>
    public int? SavedSearchId { get; set; }
    /// <summary>See <see cref="JobDedupe.Key"/>.</summary>
    public string DedupeKey { get; set; } = "";
    public DateTimeOffset DiscoveredAt { get; set; }
    /// <summary>When the listing page was read; null until then.</summary>
    public DateTimeOffset? DetailsFetchedAt { get; set; }

    public static JobPosting Discover(JobSource source, JobSummary summary, int savedSearchId, DateTimeOffset now) => new()
    {
        Source = source,
        ExternalId = summary.ExternalId,
        Title = summary.Title,
        Company = summary.Company,
        Location = summary.Location,
        Url = summary.Url,
        SalaryText = summary.SalaryText,
        PostedAt = summary.PostedAt,
        SavedSearchId = savedSearchId,
        DedupeKey = JobDedupe.Key(summary.Title, summary.Company),
        DiscoveredAt = now,
    };

    public void ApplyDetails(JobDetails details, DateTimeOffset now)
    {
        Description = details.Description;
        ApplyType = details.ApplyType;
        SalaryText = details.SalaryText ?? SalaryText;
        Location = details.Location ?? Location;
        DetailsFetchedAt = now;
    }

    public void MoveTo(JobStatus next)
    {
        if (!JobStatusTransitions.CanMove(Status, next))
        {
            throw new InvalidOperationException($"A job can't move from {Status} to {next}.");
        }

        Status = next;
    }

    public void Reject(string reason)
    {
        MoveTo(JobStatus.Rejected);
        RejectReason = reason;
    }
}
```

`src/LeaveNow.Core/Sites/SiteProblem.cs`:

```csharp
namespace LeaveNow.Core.Sites;

public enum SiteProblem
{
    /// <summary>A CAPTCHA or "unusual activity" page. Never bypassed.</summary>
    Captcha,
    /// <summary>The site showed its login page.</summary>
    LoggedOut,
    /// <summary>The page didn't look as expected: missing element, timeout, error page.</summary>
    PageFailed,
}

public sealed class SiteProblemException(SiteProblem problem, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public SiteProblem Problem { get; } = problem;
}
```

`src/LeaveNow.Core/Sites/SitePause.cs`:

```csharp
namespace LeaveNow.Core.Sites;

public enum SitePauseReason
{
    Captcha,
    LoggedOut,
    RepeatedFailures,
}

/// <summary>Pause the site once the problem has happened <paramref name="AfterFailures"/> times in a row, for <paramref name="Duration"/> (null: until the user resumes it).</summary>
public sealed record PauseRule(SitePauseReason Reason, int AfterFailures, TimeSpan? Duration);
```

`src/LeaveNow.Core/Sites/SiteState.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

/// <summary>
/// One row per site (design §5): whether discovery may use it now. Problems pause it per
/// <see cref="DiscoveryPolicy.PauseRuleFor"/>; only <see cref="Resume"/> or an expired pause un-pauses it.
/// </summary>
public class SiteState
{
    public JobSource Site { get; set; }
    public SitePauseReason? PauseReason { get; private set; }
    /// <summary>When the pause ends. Null while paused means until the user resumes the site.</summary>
    public DateTimeOffset? PausedUntil { get; private set; }
    public int ConsecutiveFailures { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? LastScanAt { get; private set; }
    /// <summary>Applying fills forms but stops before Submit while true (design §8). Used from milestone 6.</summary>
    public bool DryRunOnly { get; set; } = true;

    public bool IsPaused(DateTimeOffset now) => PauseReason is not null && (PausedUntil is null || PausedUntil > now);

    /// <summary>False while paused. Otherwise clears a pause that has run out and returns true.</summary>
    public bool TryBeginScan(DateTimeOffset now)
    {
        if (IsPaused(now))
        {
            return false;
        }

        if (PauseReason is not null)
        {
            Resume();
        }

        return true;
    }

    public void RecordSuccess()
    {
        ConsecutiveFailures = 0;
        LastError = null;
    }

    public void RecordProblem(SiteProblem problem, string detail, DateTimeOffset now, DiscoveryPolicy policy)
    {
        ConsecutiveFailures++;
        LastError = $"{problem}: {detail}";
        var rule = policy.PauseRuleFor(problem);
        if (ConsecutiveFailures >= rule.AfterFailures)
        {
            PauseReason = rule.Reason;
            PausedUntil = rule.Duration is { } duration ? now + duration : null;
        }
    }

    public void MarkScanned(DateTimeOffset now) => LastScanAt = now;

    public void Resume()
    {
        PauseReason = null;
        PausedUntil = null;
        ConsecutiveFailures = 0;
        LastError = null;
    }
}
```

`src/LeaveNow.Core/Discovery/IRandom.cs`:

```csharp
namespace LeaveNow.Core.Discovery;

/// <summary>Randomness for pacing, injected so tests can pin it.</summary>
public interface IRandom
{
    /// <summary>A value from 0 (inclusive) to 1 (exclusive).</summary>
    double NextDouble();
}
```

`src/LeaveNow.Core/Discovery/DiscoveryPolicy.cs`:

```csharp
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Discovery;

/// <summary>
/// Every pacing and safety number for discovery (design §1, §4, §7) in one place. Bound from the
/// "Discovery:Policy" configuration section; the defaults are the design's values.
/// </summary>
public sealed record DiscoveryPolicy
{
    public int MinResultPages { get; init; } = 1;
    public int MaxResultPages { get; init; } = 3;
    /// <summary>New listings stored per site in one run; the rest wait for the next run.</summary>
    public int MaxNewJobsPerSiteRun { get; init; } = 15;
    public TimeSpan MinPageDelay { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan MaxPageDelay { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan MinScanInterval { get; init; } = TimeSpan.FromHours(2);
    public TimeSpan MaxScanInterval { get; init; } = TimeSpan.FromHours(4);
    /// <summary>A new listing with the same title and company as one found this recently is a repost.</summary>
    public TimeSpan RepostWindow { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan CaptchaPause { get; init; } = TimeSpan.FromHours(24);
    public int FailuresBeforePause { get; init; } = 3;

    public int PagesToRead(IRandom random) =>
        Math.Min(MaxResultPages, MinResultPages + (int)(random.NextDouble() * (MaxResultPages - MinResultPages + 1)));

    public TimeSpan NextPageDelay(IRandom random) => Between(MinPageDelay, MaxPageDelay, random);

    public TimeSpan NextScanDelay(IRandom random) => Between(MinScanInterval, MaxScanInterval, random);

    public PauseRule PauseRuleFor(SiteProblem problem) => problem switch
    {
        SiteProblem.Captcha => new PauseRule(SitePauseReason.Captcha, AfterFailures: 1, Duration: CaptchaPause),
        SiteProblem.LoggedOut => new PauseRule(SitePauseReason.LoggedOut, AfterFailures: 1, Duration: null),
        SiteProblem.PageFailed => new PauseRule(SitePauseReason.RepeatedFailures, AfterFailures: FailuresBeforePause, Duration: null),
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, null),
    };

    private static TimeSpan Between(TimeSpan min, TimeSpan max, IRandom random) => min + (max - min) * random.NextDouble();
}
```

`src/LeaveNow.Core/Discovery/ScanSchedule.cs`:

```csharp
namespace LeaveNow.Core.Discovery;

/// <summary>Single row (Id = 1): when the next automatic scan is due. The recurring discovery tick checks it.</summary>
public class ScanSchedule
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public DateTimeOffset? NextScanAt { get; private set; }
    public DateTimeOffset? LastStartedAt { get; private set; }
    public DateTimeOffset? LastFinishedAt { get; private set; }

    /// <summary>Due before the first scan, and once the scheduled time has passed.</summary>
    public bool IsDue(DateTimeOffset now) => NextScanAt is null || NextScanAt <= now;

    public void Started(DateTimeOffset now) => LastStartedAt = now;

    public void Finished(DateTimeOffset now, TimeSpan untilNext)
    {
        LastFinishedAt = now;
        NextScanAt = now + untilNext;
    }
}
```

- [ ] **Step 4: Run the Core tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: `Passed!  - Failed: 0, Passed: 92` (67 + 9 job posting + 7 site state + 7 policy + 2 schedule).

- [ ] **Step 5: Map the new data**

Replace `src/LeaveNow.Infrastructure/Persistence/LeaveNowDbContext.cs` with:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LeaveNow.Infrastructure.Persistence;

public class LeaveNowDbContext(DbContextOptions<LeaveNowDbContext> options) : DbContext(options)
{
    public DbSet<JobPosting> Jobs => Set<JobPosting>();
    public DbSet<UserProfile> Profiles => Set<UserProfile>();
    public DbSet<JobPreferences> Preferences => Set<JobPreferences>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<AnswerBankEntry> AnswerBank => Set<AnswerBankEntry>();
    public DbSet<SiteState> SiteStates => Set<SiteState>();
    public DbSet<ScanSchedule> ScanSchedules => Set<ScanSchedule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobPosting>(job =>
        {
            job.HasIndex(j => new { j.Source, j.ExternalId }).IsUnique();
            job.HasIndex(j => j.Status);
            job.HasIndex(j => j.DiscoveredAt);
            job.HasIndex(j => new { j.DedupeKey, j.DiscoveredAt });
            job.Property(j => j.Source).HasConversion<string>();
            job.Property(j => j.Status).HasConversion<string>();
            job.Property(j => j.ApplyType).HasConversion<string>();
            job.HasOne<SavedSearch>().WithMany().HasForeignKey(j => j.SavedSearchId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<UserProfile>(profile =>
        {
            profile.Property(p => p.Id).ValueGeneratedNever();
            profile.Property(p => p.Data).HasConversion(ProfileDataJson.Converter, ProfileDataJson.Comparer).HasColumnType("jsonb");
        });

        modelBuilder.Entity<JobPreferences>(preferences =>
        {
            preferences.Property(p => p.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<AnswerBankEntry>(answer =>
        {
            answer.HasIndex(a => a.NormalizedQuestion).IsUnique();
            answer.Property(a => a.Source).HasConversion<string>();
        });

        modelBuilder.Entity<SiteState>(site =>
        {
            site.HasKey(s => s.Site);
            site.Property(s => s.Site).HasConversion<string>();
            site.Property(s => s.PauseReason).HasConversion<string>();
            site.HasData(new SiteState { Site = JobSource.LinkedIn }, new SiteState { Site = JobSource.JobStreet });
        });

        modelBuilder.Entity<ScanSchedule>(schedule =>
        {
            schedule.Property(s => s.Id).ValueGeneratedNever();
            schedule.HasData(new ScanSchedule());
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Npgsql refuses non-UTC offsets for timestamptz, so normalize here instead of trusting every caller.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    private sealed class UtcDateTimeOffsetConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(),
        value => value);
}
```

- [ ] **Step 6: Generate the migration**

Run:

```bash
dotnet tool restore
dotnet tool run dotnet-ef migrations add AddDiscovery --project src/LeaveNow.Infrastructure --startup-project src/LeaveNow.Api --output-dir Persistence/Migrations
```

Expected: `Done. To undo this action, use 'ef migrations remove'`. Open the new `*_AddDiscovery.cs` and check that it: adds the columns `SalaryText`, `PostedAt`, `RejectReason`, `SavedSearchId`, `DedupeKey` and `DetailsFetchedAt` to `Jobs`; creates `IX_Jobs_DiscoveredAt`, `IX_Jobs_DedupeKey_DiscoveredAt` and `IX_Jobs_SavedSearchId`; adds `FK_Jobs_SavedSearches_SavedSearchId` with `onDelete: ReferentialAction.SetNull`; creates tables `SiteStates` (inserting rows `LinkedIn` and `JobStreet` with `DryRunOnly = true`) and `ScanSchedules` (inserting row `1`).

- [ ] **Step 7: Run the persistence and API tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 24` (19 existing + 5 new). If `Migrate()` throws about pending model changes, the migration from Step 6 is missing or stale: remove it with `dotnet tool run dotnet-ef migrations remove --project src/LeaveNow.Infrastructure --startup-project src/LeaveNow.Api` and redo Step 6.

Run: `dotnet test tests/LeaveNow.Api.Tests`
Expected: `Passed!  - Failed: 0, Passed: 17` (the API applies the new migration at startup).

- [ ] **Step 8: Commit**

```bash
git add src/LeaveNow.Core src/LeaveNow.Infrastructure tests/Shared/FixedRandom.cs tests/LeaveNow.Core.Tests tests/LeaveNow.Infrastructure.Tests
git commit -m "Add the discovery data model: job lifecycle, site state, pacing policy and scan schedule"
```

---

### Task 3: Screening rules

**Files:**
- Create: `src/LeaveNow.Core/Screening/ScreeningResult.cs`
- Create: `src/LeaveNow.Core/Screening/JobScreener.cs`
- Modify: `src/LeaveNow.Core/Jobs/JobPosting.cs` (add `ApplyScreening`)
- Test: `tests/LeaveNow.Core.Tests/Screening/JobScreenerTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Jobs/JobPostingTests.cs` (add two tests)

**Data shape:** `ScreeningResult` is a closed union: `ScreeningResult.Passed` (one shared instance, `ScreeningResult.Pass`) or `ScreeningResult.Rejected(RejectionRule Rule, string Reason)`. `Reason` is the exact text stored in `JobPosting.RejectReason` and shown on the Jobs page. `RejectionRule` is `ExcludedCompany | BannedKeyword | SalaryBelowFloor | TooManyYearsRequired`, checked in that order; the first match wins. No database change: `ApplyScreening` is a method.

**Interfaces:**
- Consumes: `JobPosting` (Task 2), `JobPreferences` (M1), `WordText`, `JobDedupe.CompanyKey`, `SalaryParser`, `RequiredYearsParser` (Task 1).
- Produces:
  - `enum RejectionRule { ExcludedCompany, BannedKeyword, SalaryBelowFloor, TooManyYearsRequired }`
  - `abstract record ScreeningResult` with `static readonly ScreeningResult Pass`, `sealed record Passed`, `sealed record Rejected(RejectionRule Rule, string Reason)`
  - `JobScreener.Screen(JobPosting job, JobPreferences preferences) : ScreeningResult`
  - `JobPosting.ApplyScreening(ScreeningResult result)`: `Rejected` calls `Reject(reason)`, `Passed` calls `MoveTo(Screened)`

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Core.Tests/Screening/JobScreenerTests.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Tests.Screening;

public class JobScreenerTests
{
    private static JobPosting Job(
        string title = "Backend Developer",
        string company = "Acme Sdn Bhd",
        string? salary = null,
        string description = "Build APIs in C#.") => new()
    {
        ExternalId = "1",
        Title = title,
        Company = company,
        Url = "https://example.com/1",
        SalaryText = salary,
        Description = description,
    };

    private static ScreeningResult.Rejected Rejected(ScreeningResult result) => Assert.IsType<ScreeningResult.Rejected>(result);

    [Fact]
    public void Passes_when_no_rule_matches()
    {
        var preferences = new JobPreferences
        {
            ExcludedCompanies = ["Globex"],
            BannedKeywords = ["Mandarin"],
            MinMonthlySalary = 5000,
            MaxYearsRequired = 5,
        };

        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(salary: "RM 6,000 per month"), preferences));
    }

    [Fact]
    public void Rejects_an_excluded_company_whatever_its_legal_suffix()
    {
        var result = Rejected(JobScreener.Screen(Job(company: "ACME (M) SDN. BHD."), new JobPreferences { ExcludedCompanies = ["Acme Sdn Bhd"] }));

        Assert.Equal(RejectionRule.ExcludedCompany, result.Rule);
        Assert.Equal("Excluded company: Acme Sdn Bhd", result.Reason);
    }

    [Fact]
    public void An_excluded_name_matches_whole_words_of_the_company()
    {
        var preferences = new JobPreferences { ExcludedCompanies = ["Acme"] };

        Assert.IsType<ScreeningResult.Rejected>(JobScreener.Screen(Job(company: "Acme Technologies Sdn Bhd"), preferences));
        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(company: "Acmes Bhd"), preferences));
    }

    [Fact]
    public void Rejects_a_banned_keyword_in_the_title_or_description()
    {
        var preferences = new JobPreferences { BannedKeywords = ["Mandarin"] };

        var inDescription = Rejected(JobScreener.Screen(Job(description: "Mandarin speaking candidates preferred."), preferences));
        var inTitle = Rejected(JobScreener.Screen(Job(title: "Backend Developer (Mandarin)"), preferences));

        Assert.Equal("Banned keyword: Mandarin", inDescription.Reason);
        Assert.Equal(RejectionRule.BannedKeyword, inTitle.Rule);
    }

    [Fact]
    public void Banned_keywords_match_whole_words_only()
    {
        var result = JobScreener.Screen(Job(description: "Join our International team."), new JobPreferences { BannedKeywords = ["intern"] });

        Assert.IsType<ScreeningResult.Passed>(result);
    }

    [Fact]
    public void Rejects_a_salary_whose_top_is_below_the_floor()
    {
        var result = Rejected(JobScreener.Screen(Job(salary: "RM 5,000 - 6,000 per month"), new JobPreferences { MinMonthlySalary = 8000 }));

        Assert.Equal(RejectionRule.SalaryBelowFloor, result.Rule);
        Assert.Equal("Salary below MYR 8,000/month: RM 5,000 - 6,000 per month", result.Reason);
    }

    [Theory]
    [InlineData("RM 7,000 - 9,000 per month")]
    [InlineData((string?)null)]
    [InlineData("Competitive")]
    [InlineData("USD 3,000 per month")]
    public void Passes_a_salary_that_reaches_the_floor_or_cannot_be_compared(string? salary)
    {
        Assert.IsType<ScreeningResult.Passed>(JobScreener.Screen(Job(salary: salary), new JobPreferences { MinMonthlySalary = 8000 }));
    }

    [Fact]
    public void Rejects_when_more_years_are_required_than_the_max()
    {
        var result = Rejected(JobScreener.Screen(Job(description: "At least 8 years of experience with .NET."), new JobPreferences { MaxYearsRequired = 5 }));

        Assert.Equal(RejectionRule.TooManyYearsRequired, result.Rule);
        Assert.Equal("Asks for 8+ years (your max is 5)", result.Reason);
    }

    [Fact]
    public void Passes_when_the_required_years_equal_the_max()
    {
        var result = JobScreener.Screen(Job(description: "5+ years of experience."), new JobPreferences { MaxYearsRequired = 5 });

        Assert.IsType<ScreeningResult.Passed>(result);
    }

    [Fact]
    public void The_first_matching_rule_wins()
    {
        var preferences = new JobPreferences { ExcludedCompanies = ["Acme"], BannedKeywords = ["C#"] };

        Assert.Equal(RejectionRule.ExcludedCompany, Rejected(JobScreener.Screen(Job(), preferences)).Rule);
    }
}
```

In `tests/LeaveNow.Core.Tests/Jobs/JobPostingTests.cs`, add `using LeaveNow.Core.Screening;` at the top and these tests inside the class:

```csharp
    [Fact]
    public void A_passing_screen_moves_the_job_to_screened()
    {
        var job = Discovered();

        job.ApplyScreening(ScreeningResult.Pass);

        Assert.Equal(JobStatus.Screened, job.Status);
        Assert.Null(job.RejectReason);
    }

    [Fact]
    public void A_failing_screen_rejects_the_job_with_its_reason()
    {
        var job = Discovered();

        job.ApplyScreening(new ScreeningResult.Rejected(RejectionRule.BannedKeyword, "Banned keyword: Mandarin"));

        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Banned keyword: Mandarin", job.RejectReason);
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: build FAILS with "The type or namespace name 'ScreeningResult' could not be found" and "The name 'JobScreener' does not exist in the current context".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Core/Screening/ScreeningResult.cs`:

```csharp
namespace LeaveNow.Core.Screening;

public enum RejectionRule
{
    ExcludedCompany,
    BannedKeyword,
    SalaryBelowFloor,
    TooManyYearsRequired,
}

/// <summary>Either <see cref="Passed"/> or <see cref="Rejected"/>; the private constructor keeps it that way.</summary>
public abstract record ScreeningResult
{
    public static readonly ScreeningResult Pass = new Passed();

    private ScreeningResult()
    {
    }

    public sealed record Passed : ScreeningResult;

    /// <param name="Reason">Stored on the job and shown on the Jobs page.</param>
    public sealed record Rejected(RejectionRule Rule, string Reason) : ScreeningResult;
}
```

`src/LeaveNow.Core/Screening/JobScreener.cs`:

```csharp
using System.Globalization;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Text;

namespace LeaveNow.Core.Screening;

/// <summary>
/// The free, no-AI screen (design §4 step 2). Rules run in order and the first match wins, so the stored reason names
/// one cause. A rule that can't tell (no salary shown, another currency, no years found) never rejects.
/// </summary>
public static class JobScreener
{
    public static ScreeningResult Screen(JobPosting job, JobPreferences preferences)
    {
        var company = JobDedupe.CompanyKey(job.Company);
        foreach (var excluded in preferences.ExcludedCompanies)
        {
            if (WordText.ContainsPhrase(company, JobDedupe.CompanyKey(excluded)))
            {
                return new ScreeningResult.Rejected(RejectionRule.ExcludedCompany, $"Excluded company: {excluded}");
            }
        }

        var text = $"{job.Title}\n{job.Description}";
        foreach (var keyword in preferences.BannedKeywords)
        {
            if (WordText.ContainsPhrase(text, keyword))
            {
                return new ScreeningResult.Rejected(RejectionRule.BannedKeyword, $"Banned keyword: {keyword}");
            }
        }

        if (preferences.MinMonthlySalary is { } floor
            && SalaryParser.ParseMonthly(job.SalaryText, preferences.SalaryCurrency) is { } salary
            && salary.Currency == preferences.SalaryCurrency
            && salary.MaxMonthly < floor)
        {
            return new ScreeningResult.Rejected(
                RejectionRule.SalaryBelowFloor,
                string.Create(CultureInfo.InvariantCulture, $"Salary below {preferences.SalaryCurrency} {floor:N0}/month: {job.SalaryText}"));
        }

        if (preferences.MaxYearsRequired is { } maxYears
            && RequiredYearsParser.Parse(job.Description) is { } years
            && years > maxYears)
        {
            return new ScreeningResult.Rejected(RejectionRule.TooManyYearsRequired, $"Asks for {years}+ years (your max is {maxYears})");
        }

        return ScreeningResult.Pass;
    }
}
```

In `src/LeaveNow.Core/Jobs/JobPosting.cs`, add `using LeaveNow.Core.Screening;` at the top and this method after `Reject`:

```csharp
    public void ApplyScreening(ScreeningResult result)
    {
        if (result is ScreeningResult.Rejected rejected)
        {
            Reject(rejected.Reason);
        }
        else
        {
            MoveTo(JobStatus.Screened);
        }
    }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: `Passed!  - Failed: 0, Passed: 107` (92 + 13 screener cases + 2 posting tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Core tests/LeaveNow.Core.Tests
git commit -m "Screen jobs on excluded companies, banned keywords, salary and years"
```

---

### Task 4: Browser session

**Files:**
- Create: `src/LeaveNow.Infrastructure/Browser/IBrowserSession.cs`
- Create: `src/LeaveNow.Infrastructure/Browser/BrowserSession.cs`
- Create: `src/LeaveNow.Infrastructure/Options/BrowserOptions.cs`
- Modify: `src/LeaveNow.Infrastructure/Options/PipelineOptions.cs` (drop the scan and profile settings that move elsewhere)
- Modify: `src/LeaveNow.Api/appsettings.json` (same)
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Create: `tests/Shared/TestClock.cs`
- Modify: `tests/LeaveNow.Infrastructure.Tests/LeaveNow.Infrastructure.Tests.csproj` (link `TestClock.cs` and `FixedRandom.cs`)
- Test: `tests/LeaveNow.Infrastructure.Tests/Browser/BrowserSessionTests.cs`

**Data shape:** A `BrowserSession` owns at most one Playwright persistent context (installed Chrome, headed, profile folder `<DataDirectory>/browser-profile`) and its current page. It is scoped: Hangfire creates one per job and disposes it when the job ends, which closes Chrome. A debug capture is two files sharing one stem, `<DataDirectory>/debug/<yyyyMMdd-HHmmss UTC>-<label slug>.html` and `.png`. `BrowserOptions` is `Channel = "chrome"`, `Headless = false`, `LoginWindowTimeout = 15 min`. The profile folder moves under `Storage:DataDirectory` (instead of `Pipeline:BrowserProfileDir`) so each verification run gets its own; the scan interval already moved into `DiscoveryPolicy` (Task 2).

**Interfaces:**
- Consumes: `StorageOptions` (M1), `TimeProvider`.
- Produces:
  - `interface IBrowserSession : IAsyncDisposable { Task<IPage> PageAsync(); Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken); Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken); }`
  - `BrowserSession(IOptions<StorageOptions>, IOptions<BrowserOptions>, TimeProvider) : IBrowserSession, IDisposable`, registered scoped
  - `BrowserOptions { const string Section = "Browser"; string Channel; bool Headless; TimeSpan LoginWindowTimeout }`
  - Test helper `LeaveNow.Tests.TestClock(DateTimeOffset now) : TimeProvider` with settable `Now` and `Advance(TimeSpan)`

- [ ] **Step 1: Write the test helper and failing tests**

`tests/Shared/TestClock.cs`:

```csharp
namespace LeaveNow.Tests;

/// <summary>A clock that only moves when the test moves it. Timers (Task.Delay) still use real time.</summary>
public sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}
```

In `tests/LeaveNow.Infrastructure.Tests/LeaveNow.Infrastructure.Tests.csproj`, in the `ItemGroup` that links `TestPostgres.cs`, add:

```xml
    <Compile Include="..\Shared\FixedRandom.cs" Link="FixedRandom.cs" />
    <Compile Include="..\Shared\TestClock.cs" Link="TestClock.cs" />
```

`tests/LeaveNow.Infrastructure.Tests/Browser/BrowserSessionTests.cs`:

```csharp
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Tests;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Browser;

/// <summary>Drives the installed Google Chrome headless against local files: never a real site, never a visible window.</summary>
public sealed class BrowserSessionTests : IDisposable
{
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-browser-tests-").FullName;
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Chrome can hold profile files for a moment after it exits; the OS temp cleanup gets them later.
        }
    }

    private BrowserSession Create(TimeSpan? loginWindowTimeout = null) => new(
        MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
        MsOptions.Create(new BrowserOptions { Headless = true, LoginWindowTimeout = loginWindowTimeout ?? TimeSpan.FromMinutes(15) }),
        _clock);

    private string LocalPage(string body)
    {
        var path = Path.Combine(_dataDirectory, $"page-{Guid.NewGuid():N}.html");
        File.WriteAllText(path, $"<html><head><title>Test</title></head><body>{body}</body></html>");
        return new Uri(path).AbsoluteUri;
    }

    [Fact]
    public async Task Keeps_the_chrome_profile_in_the_data_directory()
    {
        await using var session = Create();

        var page = await session.PageAsync();
        await page.GotoAsync(LocalPage("<p>hello</p>"));

        Assert.NotEmpty(Directory.EnumerateFileSystemEntries(Path.Combine(_dataDirectory, "browser-profile")));
    }

    [Fact]
    public async Task Debug_capture_saves_the_page_html_and_a_screenshot()
    {
        await using var session = Create();
        var page = await session.PageAsync();
        await page.GotoAsync(LocalPage("<h1>Selector missing here</h1>"));

        var stem = await session.SaveDebugCaptureAsync("LinkedIn search", CancellationToken.None);

        Assert.Equal(Path.Combine(_dataDirectory, "debug", "20261201-093000-linkedin-search"), stem);
        Assert.Contains("Selector missing here", await File.ReadAllTextAsync(stem + ".html"));
        Assert.True(new FileInfo(stem + ".png").Length > 0);
    }

    [Fact]
    public async Task Debug_capture_before_any_page_is_open_does_nothing()
    {
        await using var session = Create();

        Assert.Null(await session.SaveDebugCaptureAsync("LinkedIn search", CancellationToken.None));
        Assert.False(Directory.Exists(Path.Combine(_dataDirectory, "browser-profile")));
    }

    [Fact]
    public async Task The_login_window_gives_up_after_the_timeout()
    {
        await using var session = Create(loginWindowTimeout: TimeSpan.FromSeconds(1));
        var loginPage = new Uri(LocalPage("<h1>Sign in</h1>"));

        await session.OpenLoginAsync(loginPage, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(loginPage.AbsoluteUri, (await session.PageAsync()).Url);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~BrowserSessionTests"`
Expected: build FAILS with "The type or namespace name 'Browser' does not exist in the namespace 'LeaveNow.Infrastructure'".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Infrastructure/Options/BrowserOptions.cs`:

```csharp
namespace LeaveNow.Infrastructure.Options;

public class BrowserOptions
{
    public const string Section = "Browser";

    /// <summary>"chrome" uses the installed Google Chrome (design §4 Rules), so no Playwright browser download is needed.</summary>
    public string Channel { get; set; } = "chrome";
    /// <summary>Always false in the app so the user can see what LeaveNow does. Only tests set it to true.</summary>
    public bool Headless { get; set; }
    /// <summary>How long the login window stays open if the user never closes it.</summary>
    public TimeSpan LoginWindowTimeout { get; set; } = TimeSpan.FromMinutes(15);
}
```

`src/LeaveNow.Infrastructure/Browser/IBrowserSession.cs`:

```csharp
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Browser;

/// <summary>LeaveNow's own Chrome window. Only use it from jobs on the browser queue (see <see cref="BrowserSession"/>).</summary>
public interface IBrowserSession : IAsyncDisposable
{
    /// <summary>The page to drive. Starts Chrome on first use.</summary>
    Task<IPage> PageAsync();

    /// <summary>Saves the current page's HTML and a screenshot under data/debug. Returns the shared file path without extension, or null if no page is open.</summary>
    Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken);

    /// <summary>Opens <paramref name="loginUrl"/> for the user to log in by hand, and returns when they close the window or the timeout passes.</summary>
    Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken);
}
```

`src/LeaveNow.Infrastructure/Browser/BrowserSession.cs`:

```csharp
using System.Globalization;
using System.Text.RegularExpressions;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Browser;

/// <summary>
/// The one Chrome window LeaveNow drives (design §4 Rules): installed Chrome, headed, with its own persistent profile
/// in data/browser-profile so site logins survive restarts, separate from the user's everyday Chrome. Scoped: each
/// Hangfire job gets its own and Chrome closes when the job ends. Chrome locks the profile folder, so only jobs on
/// the single-worker browser queue may use it.
/// </summary>
public sealed partial class BrowserSession(
    IOptions<StorageOptions> storage,
    IOptions<BrowserOptions> options,
    TimeProvider clock) : IBrowserSession, IDisposable
{
    private IPlaywright? _playwright;
    private IBrowserContext? _context;
    private IPage? _page;
    private bool _contextClosed;

    private string ProfileDirectory => Path.Combine(storage.Value.DataDirectory, "browser-profile");

    public async Task<IPage> PageAsync()
    {
        if (_page is { IsClosed: false })
        {
            return _page;
        }

        if (_context is null || _contextClosed)
        {
            await CloseAsync();
            Directory.CreateDirectory(ProfileDirectory);
            _playwright = await Playwright.CreateAsync();
            _context = await _playwright.Chromium.LaunchPersistentContextAsync(ProfileDirectory, new()
            {
                Channel = options.Value.Channel,
                Headless = options.Value.Headless,
                ViewportSize = ViewportSize.NoViewport,
            });
            _contextClosed = false;
            _context.Close += (_, _) => _contextClosed = true;
        }

        _page = _context.Pages.FirstOrDefault(page => !page.IsClosed) ?? await _context.NewPageAsync();
        return _page;
    }

    public async Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken)
    {
        if (_page is not { IsClosed: false } page)
        {
            return null;
        }

        var directory = Path.Combine(storage.Value.DataDirectory, "debug");
        Directory.CreateDirectory(directory);
        var stem = Path.Combine(directory, $"{clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Slug(label)}");
        try
        {
            await File.WriteAllTextAsync(stem + ".html", await page.ContentAsync(), cancellationToken);
            await page.ScreenshotAsync(new() { Path = stem + ".png", FullPage = true });
            return stem;
        }
        catch (PlaywrightException)
        {
            // The page crashed or closed mid-capture; the failure is still recorded on the site, just without files.
            return null;
        }
    }

    public async Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken)
    {
        var page = await PageAsync();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => closed.TrySetResult();
        _context!.Close += (_, _) => closed.TrySetResult();
        await page.GotoAsync(loginUrl.AbsoluteUri);
        await Task.WhenAny(closed.Task, Task.Delay(options.Value.LoginWindowTimeout, clock, cancellationToken));
    }

    public async ValueTask DisposeAsync() => await CloseAsync();

    // Hangfire disposes each job's DI scope synchronously.
    public void Dispose() => CloseAsync().GetAwaiter().GetResult();

    private async Task CloseAsync()
    {
        if (_context is not null && !_contextClosed)
        {
            try
            {
                await _context.CloseAsync();
            }
            catch (PlaywrightException)
            {
                // Chrome is already gone.
            }
        }

        _playwright?.Dispose();
        _playwright = null;
        _context = null;
        _page = null;
    }

    private static string Slug(string label) => NonWord().Replace(label.ToLowerInvariant(), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonWord();
}
```

Replace `src/LeaveNow.Infrastructure/Options/PipelineOptions.cs` with:

```csharp
namespace LeaveNow.Infrastructure.Options;

public class PipelineOptions
{
    public const string Section = "Pipeline";

    public int ScoreThreshold { get; set; } = 70;
    public int ScreeningCutoff { get; set; } = 50;
    public int DailyApplyCap { get; set; } = 10;
}
```

In `src/LeaveNow.Api/appsettings.json`, replace the `Pipeline` section with:

```json
  "Pipeline": {
    "ScoreThreshold": 70,
    "ScreeningCutoff": 50,
    "DailyApplyCap": 10
  },
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add `using LeaveNow.Infrastructure.Browser;` at the top, add after the `services.Configure<StorageOptions>(...)` line:

```csharp
        services.Configure<BrowserOptions>(configuration.GetSection(BrowserOptions.Section));
```

and add after `services.AddSingleton<ResumeFileStore>();`:

```csharp
        services.AddScoped<IBrowserSession, BrowserSession>();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 28` (24 + 4 browser tests). The browser tests need Google Chrome installed; if they fail with "Chromium distribution 'chrome' is not found", install Chrome rather than changing the channel.

Run: `dotnet build LeaveNow.slnx`
Expected: `Build succeeded.` (nothing else read the removed `PipelineOptions` properties).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure src/LeaveNow.Api/appsettings.json tests/Shared/TestClock.cs tests/LeaveNow.Infrastructure.Tests
git commit -m "Run Playwright in one headed Chrome profile per browser job"
```

---

### Task 5: Job site contract and fixture site

**Files:**
- Create: `src/LeaveNow.Core/Sites/IJobSite.cs`
- Create: `src/LeaveNow.Core/Sites/JobSites.cs`
- Modify: `src/LeaveNow.Core/Settings/SavedSearch.cs` (add `Includes`)
- Create: `src/LeaveNow.Infrastructure/Sites/FixtureJobSite.cs`
- Create: `src/LeaveNow.Infrastructure/Options/DiscoveryOptions.cs`
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Test: `tests/LeaveNow.Core.Tests/Sites/JobSitesTests.cs`
- Test: `tests/LeaveNow.Core.Tests/Settings/SavedSearchTests.cs` (add one test)
- Test: `tests/LeaveNow.Infrastructure.Tests/Sites/FixtureJobSiteTests.cs`

**Data shape:**
- `IJobSite` reads one results page at a time (`pageNumber` from 1) and one listing by URL, and throws `SiteProblemException` for a CAPTCHA, a login page or an unexpected page.
- `JobSiteInfo(string DisplayName, Uri LoginUrl, string Domain)` per `JobSource` in `JobSites.All`.
- `SiteFixture { List<List<JobSummary>> Pages; Dictionary<string, JobDetails> Details; SiteProblem? SearchProblem }`. The fixture file is a JSON object keyed by site name, for example `{ "LinkedIn": { "pages": [[…]], "details": { "<url>": {…} } }, "JobStreet": { "searchProblem": "Captcha" } }`.
- `DiscoveryOptions` (section `Discovery`): `AutoScan = true`, `FixtureFile?`, `Policy = new DiscoveryPolicy()`.

**Interfaces:**
- Consumes: `JobSummary`, `SearchPage`, `JobDetails`, `SiteProblem`, `SiteProblemException`, `DiscoveryPolicy` (Task 2), `SavedSearch` (M1).
- Produces:
  - `interface IJobSite { JobSource Source { get; } Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken); Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken); }`
  - `JobSites.All : IReadOnlyDictionary<JobSource, JobSiteInfo>`, `JobSites.IsOnSite(JobSource site, Uri url) : bool`
  - `SavedSearch.Includes(JobSource site) : bool`
  - `FixtureJobSite(JobSource source, SiteFixture fixture) : IJobSite` with `List<int> PagesRequested`, `List<string> DetailsRequested`, `static IReadOnlyList<FixtureJobSite> LoadFile(string path)`
  - `DiscoveryOptions { const string Section = "Discovery"; bool AutoScan; string? FixtureFile; DiscoveryPolicy Policy }`
  - When `Discovery:FixtureFile` is set, its sites are registered as the app's `IJobSite`s.

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Core.Tests/Sites/JobSitesTests.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Sites;

public class JobSitesTests
{
    [Theory]
    [InlineData(JobSource.LinkedIn, "https://www.linkedin.com/jobs/search/?keywords=dev", true)]
    [InlineData(JobSource.LinkedIn, "http://www.linkedin.com/jobs/view/1", false)]
    [InlineData(JobSource.LinkedIn, "https://evil-linkedin.com/", false)]
    [InlineData(JobSource.JobStreet, "https://my.jobstreet.com/job/123", true)]
    [InlineData(JobSource.JobStreet, "https://www.linkedin.com/jobs/view/1", false)]
    public void Only_https_pages_on_the_sites_own_domain_count(JobSource site, string url, bool expected)
    {
        Assert.Equal(expected, JobSites.IsOnSite(site, new Uri(url)));
    }

    [Fact]
    public void Every_site_has_its_details()
    {
        Assert.All(Enum.GetValues<JobSource>(), source => Assert.True(JobSites.All.ContainsKey(source)));
    }
}
```

In `tests/LeaveNow.Core.Tests/Settings/SavedSearchTests.cs`, add `using LeaveNow.Core.Jobs;` at the top and this test inside the class:

```csharp
    [Fact]
    public void Includes_only_the_sites_it_is_set_to_search()
    {
        var search = new SavedSearch { Keywords = "React", IncludeLinkedIn = true, IncludeJobStreet = false };

        Assert.True(search.Includes(JobSource.LinkedIn));
        Assert.False(search.Includes(JobSource.JobStreet));
    }
```

`tests/LeaveNow.Infrastructure.Tests/Sites/FixtureJobSiteTests.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class FixtureJobSiteTests
{
    private static readonly JobSummary First = new("1", "Backend Developer", "Acme", "Penang", "https://jobs.example/1", "RM 9,000 per month", null);
    private static readonly JobSummary Second = new("2", "Frontend Developer", "Acme", null, "https://jobs.example/2", null, null);
    private static readonly SavedSearch Search = new() { Keywords = "Developer" };

    [Fact]
    public async Task Serves_pages_in_order_and_says_whether_another_follows()
    {
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[First], [Second]] });

        var page1 = await site.SearchAsync(Search, 1, CancellationToken.None);
        var page2 = await site.SearchAsync(Search, 2, CancellationToken.None);

        Assert.Equal([First], page1.Jobs);
        Assert.True(page1.HasNextPage);
        Assert.Equal([Second], page2.Jobs);
        Assert.False(page2.HasNextPage);
        Assert.Equal([1, 2], site.PagesRequested);
    }

    [Fact]
    public async Task A_page_past_the_end_is_empty()
    {
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[First]] });

        var page = await site.SearchAsync(Search, 3, CancellationToken.None);

        Assert.Empty(page.Jobs);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public async Task A_listing_it_does_not_know_is_a_failed_page()
    {
        var site = new FixtureJobSite(JobSource.JobStreet, new SiteFixture { Pages = [[First]] });

        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => site.GetDetailsAsync(First.Url, CancellationToken.None));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
        Assert.Equal([First.Url], site.DetailsRequested);
    }

    [Fact]
    public async Task A_search_problem_is_thrown_like_a_real_site_would()
    {
        var site = new FixtureJobSite(JobSource.JobStreet, new SiteFixture { SearchProblem = SiteProblem.Captcha });

        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => site.SearchAsync(Search, 1, CancellationToken.None));

        Assert.Equal(SiteProblem.Captcha, problem.Problem);
    }

    [Fact]
    public async Task Loads_sites_from_a_fixture_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-sites-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
            {
              "LinkedIn": {
                "pages": [[{ "externalId": "li-1", "title": "Backend Developer", "company": "Acme", "location": "Kuala Lumpur",
                             "url": "https://example.com/li-1", "salaryText": "RM 9,000 per month", "postedAt": null }]],
                "details": { "https://example.com/li-1": { "description": "Build APIs.", "applyType": "InSite" } }
              },
              "JobStreet": { "searchProblem": "Captcha" }
            }
            """);
        try
        {
            var sites = FixtureJobSite.LoadFile(path);

            Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], sites.Select(site => site.Source));
            var page = await sites[0].SearchAsync(Search, 1, CancellationToken.None);
            Assert.Equal("RM 9,000 per month", Assert.Single(page.Jobs).SalaryText);
            Assert.Equal(ApplyType.InSite, (await sites[0].GetDetailsAsync("https://example.com/li-1", CancellationToken.None)).ApplyType);
            var problem = await Assert.ThrowsAsync<SiteProblemException>(() => sites[1].SearchAsync(Search, 1, CancellationToken.None));
            Assert.Equal(SiteProblem.Captcha, problem.Problem);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: build FAILS with "The name 'JobSites' does not exist in the current context" and "'SavedSearch' does not contain a definition for 'Includes'".

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~FixtureJobSiteTests"`
Expected: build FAILS with "The type or namespace name 'Sites' does not exist in the namespace 'LeaveNow.Infrastructure'".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Core/Sites/IJobSite.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Sites;

/// <summary>
/// One job site (design §3). Implementations only read pages; the caller decides how many pages to read and paces
/// every page load. On a CAPTCHA, login page or unexpected page they throw <see cref="SiteProblemException"/>.
/// Applying (<c>ApplyAsync</c>) is added in milestone 6 with the types it needs.
/// </summary>
public interface IJobSite
{
    JobSource Source { get; }

    /// <summary>Reads one page of results for the saved search. <paramref name="pageNumber"/> starts at 1.</summary>
    Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken);

    /// <summary>Opens the listing at <paramref name="url"/> and reads it.</summary>
    Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken);
}
```

`src/LeaveNow.Core/Sites/JobSites.cs`:

```csharp
using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Sites;

public sealed record JobSiteInfo(string DisplayName, Uri LoginUrl, string Domain);

/// <summary>Fixed facts about each supported site.</summary>
public static class JobSites
{
    public static readonly IReadOnlyDictionary<JobSource, JobSiteInfo> All = new Dictionary<JobSource, JobSiteInfo>
    {
        [JobSource.LinkedIn] = new("LinkedIn", new Uri("https://www.linkedin.com/login"), "linkedin.com"),
        // JobStreet Malaysia has no stable direct login URL; the user clicks Sign in on the home page.
        [JobSource.JobStreet] = new("JobStreet", new Uri("https://my.jobstreet.com/"), "jobstreet.com"),
    };

    /// <summary>True for an https address on the site's own domain or one of its subdomains.</summary>
    public static bool IsOnSite(JobSource site, Uri url) =>
        All.TryGetValue(site, out var info)
        && url.Scheme == Uri.UriSchemeHttps
        && (url.Host == info.Domain || url.Host.EndsWith("." + info.Domain, StringComparison.OrdinalIgnoreCase));
}
```

In `src/LeaveNow.Core/Settings/SavedSearch.cs`, add `using LeaveNow.Core.Jobs;` at the top and this method after `Normalize`:

```csharp
    public bool Includes(JobSource site) => site switch
    {
        JobSource.LinkedIn => IncludeLinkedIn,
        JobSource.JobStreet => IncludeJobStreet,
        _ => false,
    };
```

`src/LeaveNow.Infrastructure/Options/DiscoveryOptions.cs`:

```csharp
using LeaveNow.Core.Discovery;

namespace LeaveNow.Infrastructure.Options;

public class DiscoveryOptions
{
    public const string Section = "Discovery";

    /// <summary>Scan on a 2-4 hour schedule. Tests and verification runs turn it off and scan only on request.</summary>
    public bool AutoScan { get; set; } = true;
    /// <summary>A JSON file of canned sites (see <c>FixtureJobSite</c>). When set, these replace the real site adapters. Verification runs only.</summary>
    public string? FixtureFile { get; set; }
    public DiscoveryPolicy Policy { get; set; } = new();
}
```

`src/LeaveNow.Infrastructure/Sites/FixtureJobSite.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>A site's result pages and listings, served from memory.</summary>
public sealed record SiteFixture
{
    public List<List<JobSummary>> Pages { get; init; } = [];
    /// <summary>Listings by URL. A URL missing here fails like a page whose layout changed.</summary>
    public Dictionary<string, JobDetails> Details { get; init; } = [];
    /// <summary>When set, every search throws this problem, as the real adapter would on that page.</summary>
    public SiteProblem? SearchProblem { get; init; }
}

/// <summary>
/// An <see cref="IJobSite"/> that never touches the network. Tests build it in code; a verification run loads it from
/// the file named by Discovery:FixtureFile, so the real app can be driven end to end without LinkedIn or JobStreet.
/// </summary>
public sealed class FixtureJobSite(JobSource source, SiteFixture fixture) : IJobSite
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public JobSource Source => source;
    public List<int> PagesRequested { get; } = [];
    public List<string> DetailsRequested { get; } = [];

    public Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken)
    {
        PagesRequested.Add(pageNumber);
        if (fixture.SearchProblem is { } problem)
        {
            throw new SiteProblemException(problem, $"Fixture {source} search shows a {problem} page.");
        }

        var jobs = pageNumber <= fixture.Pages.Count ? fixture.Pages[pageNumber - 1] : [];
        return Task.FromResult(new SearchPage(jobs, pageNumber < fixture.Pages.Count));
    }

    public Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken)
    {
        DetailsRequested.Add(url);
        return fixture.Details.TryGetValue(url, out var details)
            ? Task.FromResult(details)
            : Task.FromException<JobDetails>(new SiteProblemException(SiteProblem.PageFailed, $"Fixture {source} has no listing at {url}."));
    }

    public static IReadOnlyList<FixtureJobSite> LoadFile(string path)
    {
        var fixtures = JsonSerializer.Deserialize<Dictionary<JobSource, SiteFixture>>(File.ReadAllText(path), Json) ?? [];
        return fixtures.Select(pair => new FixtureJobSite(pair.Key, pair.Value)).ToList();
    }
}
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add `using LeaveNow.Core.Sites;` and `using LeaveNow.Infrastructure.Sites;` at the top, add after the `services.Configure<BrowserOptions>(...)` line:

```csharp
        services.Configure<DiscoveryOptions>(configuration.GetSection(DiscoveryOptions.Section));
```

and add after `services.AddScoped<IBrowserSession, BrowserSession>();`:

```csharp
        // Replaces the real site adapters (none until milestone 2b), so a verification run never reaches LinkedIn or JobStreet.
        var fixtureFile = configuration[$"{DiscoveryOptions.Section}:{nameof(DiscoveryOptions.FixtureFile)}"];
        if (!string.IsNullOrWhiteSpace(fixtureFile))
        {
            foreach (var site in FixtureJobSite.LoadFile(fixtureFile))
            {
                services.AddSingleton<IJobSite>(site);
            }
        }
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Core.Tests`
Expected: `Passed!  - Failed: 0, Passed: 114` (107 + 6 job sites + 1 saved search).

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 33` (28 + 5 fixture site tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Core src/LeaveNow.Infrastructure tests/LeaveNow.Core.Tests tests/LeaveNow.Infrastructure.Tests
git commit -m "Add the job site contract and a fixture site for tests and verification"
```

---

### Task 6: Discovery runner

**Files:**
- Create: `src/LeaveNow.Infrastructure/Discovery/IDelay.cs`
- Create: `src/LeaveNow.Infrastructure/Discovery/SystemRandom.cs`
- Create: `src/LeaveNow.Infrastructure/Discovery/DiscoveryRunner.cs`
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Create: `tests/LeaveNow.Infrastructure.Tests/Discovery/RecordingDelay.cs`
- Test: `tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryRunnerTests.cs`

**Data shape:** A run walks sites → enabled saved searches that include the site → result pages (`DiscoveryPolicy.PagesToRead`, stopping early when `HasNextPage` is false) → listings. A listing is new unless a row has the same `(Source, ExternalId)`, or the same `DedupeKey` with `DiscoveredAt` inside `RepostWindow`. Each new listing is a `JobPosting` row saved as `Discovered` before anything else happens; the screen on results-page data runs next; only if it passes is the listing page read (`DetailsFetchedAt` set and saved), and then the full screen moves it to `Screened` or `Rejected` (saved). A per-site counter stops storing new listings at `MaxNewJobsPerSiteRun`. Every page load except the run's first waits `NextPageDelay`. Jobs still `Discovered` from an earlier run are finished first.

**Interfaces:**
- Consumes: `IJobSite`, `FixtureJobSite`, `SiteFixture`, `DiscoveryOptions` (Task 5), `JobPosting`, `JobDedupe`, `SiteState`, `DiscoveryPolicy`, `IRandom` (Tasks 1-2), `JobScreener`, `ScreeningResult` (Task 3), `LeaveNowDbContext.SiteStates` (Task 2), `FixedRandom`, `TestClock` (Tasks 2 and 4).
- Produces:
  - `interface IDelay { Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken); }` and `TaskDelay(TimeProvider) : IDelay` (singleton)
  - `SystemRandom : IRandom` (singleton)
  - `DiscoveryRunner(LeaveNowDbContext db, IEnumerable<IJobSite> sites, IDelay delay, IRandom random, TimeProvider clock, IOptions<DiscoveryOptions> options, ILogger<DiscoveryRunner> logger)` with `Task RunAsync(CancellationToken cancellationToken)` (scoped). Task 7 adds an `IBrowserSession browser` parameter after `sites`.
  - Test helper `RecordingDelay : IDelay` with `List<TimeSpan> Waits`

- [ ] **Step 1: Write the test helper and failing tests**

`tests/LeaveNow.Infrastructure.Tests/Discovery/RecordingDelay.cs`:

```csharp
using LeaveNow.Infrastructure.Discovery;

namespace LeaveNow.Infrastructure.Tests.Discovery;

/// <summary>Records each pause instead of waiting.</summary>
public sealed class RecordingDelay : IDelay
{
    public List<TimeSpan> Waits { get; } = [];

    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        Waits.Add(delay);
        return Task.CompletedTask;
    }
}
```

`tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryRunnerTests.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class DiscoveryRunnerTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingDelay _delay = new();

    public void Dispose() => _db.Dispose();

    // Each listing gets its own title unless a test sets one, so listings don't look like reposts of each other.
    private static JobSummary Listing(string id, string? title = null, string company = "Acme", string? salary = null) =>
        new(id, title ?? $"Backend Developer {id}", company, "Kuala Lumpur", $"https://jobs.example/{id}", salary, null);

    private static FixtureJobSite Site(JobSource source, JobSummary[][] pages) => new(source, new SiteFixture
    {
        Pages = pages.Select(page => page.ToList()).ToList(),
        Details = pages.SelectMany(page => page).ToDictionary(job => job.Url, _ => new JobDetails("Build APIs in C#.", ApplyType.InSite)),
    });

    private async Task<SavedSearch> AddSearchAsync(bool linkedIn = true, bool jobStreet = true, bool enabled = true)
    {
        await using var db = _db.Create();
        var search = new SavedSearch { Keywords = "Backend", IncludeLinkedIn = linkedIn, IncludeJobStreet = jobStreet, Enabled = enabled };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();
        return search;
    }

    private async Task SavePreferencesAsync(JobPreferences preferences)
    {
        await using var db = _db.Create();
        db.Preferences.Add(preferences);
        await db.SaveChangesAsync();
    }

    private async Task SeedScreenedJobAsync(JobSource source, JobSummary listing, int searchId, DateTimeOffset discoveredAt)
    {
        await using var db = _db.Create();
        var job = JobPosting.Discover(source, listing, searchId, discoveredAt);
        job.MoveTo(JobStatus.Screened);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
    }

    private async Task RunAsync(IJobSite[] sites, DiscoveryPolicy? policy = null, double random = 0.999)
    {
        await using var db = _db.Create();
        var runner = new DiscoveryRunner(
            db, sites, _delay, new FixedRandom(random), _clock,
            MsOptions.Create(new DiscoveryOptions { Policy = policy ?? new DiscoveryPolicy() }),
            NullLogger<DiscoveryRunner>.Instance);
        await runner.RunAsync(CancellationToken.None);
    }

    private async Task<List<JobPosting>> JobsAsync()
    {
        await using var db = _db.Create();
        return await db.Jobs.AsNoTracking().OrderBy(j => j.Id).ToListAsync();
    }

    [Fact]
    public async Task Stores_new_listings_reads_each_one_and_screens_it()
    {
        var search = await AddSearchAsync();
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2", title: "Frontend Developer")]]);

        await RunAsync([site]);

        var jobs = await JobsAsync();
        Assert.Equal(["1", "2"], jobs.Select(j => j.ExternalId));
        Assert.All(jobs, job =>
        {
            Assert.Equal(JobStatus.Screened, job.Status);
            Assert.Equal("Build APIs in C#.", job.Description);
            Assert.Equal(ApplyType.InSite, job.ApplyType);
            Assert.Equal(search.Id, job.SavedSearchId);
            Assert.Equal(_clock.Now, job.DiscoveredAt);
            Assert.Equal(_clock.Now, job.DetailsFetchedAt);
        });
    }

    [Fact]
    public async Task Rejects_a_skipped_company_from_the_results_page_without_opening_the_listing()
    {
        await AddSearchAsync();
        await SavePreferencesAsync(new JobPreferences { ExcludedCompanies = ["Globex"] });
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2", company: "Globex Sdn Bhd")]]);

        await RunAsync([site]);

        var globex = (await JobsAsync()).Single(j => j.ExternalId == "2");
        Assert.Equal(JobStatus.Rejected, globex.Status);
        Assert.Equal("Excluded company: Globex", globex.RejectReason);
        Assert.Null(globex.DetailsFetchedAt);
        Assert.Equal(["https://jobs.example/1"], site.DetailsRequested);
    }

    [Fact]
    public async Task Rejects_on_the_listing_text_after_reading_it()
    {
        await AddSearchAsync();
        await SavePreferencesAsync(new JobPreferences { MaxYearsRequired = 3 });
        var listing = Listing("1");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            Pages = [[listing]],
            Details = new() { [listing.Url] = new JobDetails("At least 6 years of experience with .NET.", ApplyType.External) },
        });

        await RunAsync([site]);

        var job = Assert.Single(await JobsAsync());
        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Asks for 6+ years (your max is 3)", job.RejectReason);
        Assert.Equal(ApplyType.External, job.ApplyType);
    }

    [Fact]
    public async Task Skips_listings_it_already_has_on_the_next_run()
    {
        await AddSearchAsync();
        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1")]])]);
        var again = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([again]);

        Assert.Single(await JobsAsync());
        Assert.Empty(again.DetailsRequested);
    }

    [Fact]
    public async Task Skips_a_repost_with_a_new_id_within_30_days()
    {
        var search = await AddSearchAsync();
        await SeedScreenedJobAsync(JobSource.LinkedIn, Listing("old", title: "Backend Developer", company: "Acme Sdn Bhd"), search.Id, _clock.Now.AddDays(-29));
        var site = Site(JobSource.JobStreet, [[Listing("new", title: "BACKEND DEVELOPER", company: "Acme (M) Sdn. Bhd.")]]);

        await RunAsync([site]);

        Assert.DoesNotContain(await JobsAsync(), j => j.ExternalId == "new");
    }

    [Fact]
    public async Task Stores_a_repost_once_the_original_is_older_than_30_days()
    {
        var search = await AddSearchAsync();
        await SeedScreenedJobAsync(JobSource.LinkedIn, Listing("old", title: "Backend Developer", company: "Acme Sdn Bhd"), search.Id, _clock.Now.AddDays(-31));
        var site = Site(JobSource.JobStreet, [[Listing("new", title: "Backend Developer", company: "Acme Sdn Bhd")]]);

        await RunAsync([site]);

        Assert.Contains(await JobsAsync(), j => j.ExternalId == "new");
    }

    [Fact]
    public async Task Reads_one_to_three_result_pages_and_stops_at_the_last_one()
    {
        await AddSearchAsync();
        JobSummary[][] fourPages = [[Listing("1")], [Listing("2")], [Listing("3")], [Listing("4")]];

        var unlucky = Site(JobSource.LinkedIn, fourPages);
        await RunAsync([unlucky], random: 0.0);
        var lucky = Site(JobSource.LinkedIn, fourPages);
        await RunAsync([lucky], random: 0.999);
        var onePage = Site(JobSource.JobStreet, [[Listing("5")]]);
        await RunAsync([onePage], random: 0.999);

        Assert.Equal([1], unlucky.PagesRequested);
        Assert.Equal([1, 2, 3], lucky.PagesRequested);
        Assert.Equal([1], onePage.PagesRequested);
    }

    [Fact]
    public async Task Stores_at_most_the_per_site_cap_of_new_listings_per_run()
    {
        await AddSearchAsync();
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2"), Listing("3")], [Listing("4")]]);

        await RunAsync([site], new DiscoveryPolicy { MaxNewJobsPerSiteRun = 2 });

        Assert.Equal(["1", "2"], (await JobsAsync()).Select(j => j.ExternalId));
        Assert.Equal([1], site.PagesRequested);
    }

    [Fact]
    public async Task Waits_a_random_human_pause_before_every_page_load_except_the_first()
    {
        await AddSearchAsync();

        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1"), Listing("2")]])], random: 0.5);

        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)], _delay.Waits);
    }

    [Fact]
    public async Task Uses_only_enabled_searches_that_include_the_site()
    {
        var linkedInOnly = await AddSearchAsync(jobStreet: false);
        await AddSearchAsync(enabled: false);
        await AddSearchAsync(linkedIn: false);
        var site = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([site]);

        Assert.Equal([1], site.PagesRequested);
        Assert.Equal(linkedInOnly.Id, Assert.Single(await JobsAsync()).SavedSearchId);
    }

    [Fact]
    public async Task Records_when_each_site_was_scanned()
    {
        await AddSearchAsync();

        await RunAsync([Site(JobSource.JobStreet, [[Listing("1")]])]);

        await using var db = _db.Create();
        Assert.Equal(_clock.Now, (await db.SiteStates.SingleAsync(s => s.Site == JobSource.JobStreet)).LastScanAt);
        Assert.Null((await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).LastScanAt);
    }

    [Fact]
    public async Task Finishes_jobs_a_previous_run_left_in_discovered()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            db.Jobs.Add(JobPosting.Discover(JobSource.LinkedIn, Listing("1"), search.Id, _clock.Now.AddHours(-3)));
            await db.SaveChangesAsync();
        }

        var site = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([site]);

        var job = Assert.Single(await JobsAsync());
        Assert.Equal(JobStatus.Screened, job.Status);
        Assert.Equal(["https://jobs.example/1"], site.DetailsRequested);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~DiscoveryRunnerTests"`
Expected: build FAILS with "The type or namespace name 'Discovery' does not exist in the namespace 'LeaveNow.Infrastructure'".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Infrastructure/Discovery/IDelay.cs`:

```csharp
namespace LeaveNow.Infrastructure.Discovery;

/// <summary>Waiting between page loads, injected so tests don't sleep.</summary>
public interface IDelay
{
    Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class TaskDelay(TimeProvider clock) : IDelay
{
    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, clock, cancellationToken);
}
```

`src/LeaveNow.Infrastructure/Discovery/SystemRandom.cs`:

```csharp
using LeaveNow.Core.Discovery;

namespace LeaveNow.Infrastructure.Discovery;

public sealed class SystemRandom : IRandom
{
    public double NextDouble() => Random.Shared.NextDouble();
}
```

`src/LeaveNow.Infrastructure/Discovery/DiscoveryRunner.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

/// <summary>
/// One discovery pass (design §4 steps 1-2). For each site: finish jobs a previous run left in Discovered, then read
/// 1-3 result pages per enabled saved search, store new listings, read each listing and screen it. Every step is saved
/// before the next page load, so after a crash or restart the next run carries on where this one stopped.
/// </summary>
public sealed class DiscoveryRunner(
    LeaveNowDbContext db,
    IEnumerable<IJobSite> sites,
    IDelay delay,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options,
    ILogger<DiscoveryRunner> logger)
{
    private bool _anyPageLoaded;

    private DiscoveryPolicy Policy => options.Value.Policy;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var searches = await db.SavedSearches.AsNoTracking().Where(s => s.Enabled).OrderBy(s => s.Id).ToListAsync(cancellationToken);

        foreach (var site in sites)
        {
            var state = await db.SiteStates.SingleAsync(s => s.Site == site.Source, cancellationToken);
            var scan = new SiteScan(site);

            await FinishPendingAsync(scan, preferences, cancellationToken);
            foreach (var search in searches.Where(s => s.Includes(site.Source)))
            {
                await ScanSearchAsync(scan, search, preferences, cancellationToken);
            }

            state.MarkScanned(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("{Site}: {Added} new listings", site.Source, scan.Added);
        }
    }

    private async Task FinishPendingAsync(SiteScan scan, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pending = await db.Jobs
            .Where(j => j.Source == scan.Site.Source && j.Status == JobStatus.Discovered)
            .OrderBy(j => j.Id)
            .ToListAsync(cancellationToken);
        foreach (var job in pending)
        {
            await ScreenAsync(scan, job, preferences, cancellationToken);
        }
    }

    private async Task ScanSearchAsync(SiteScan scan, SavedSearch search, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pages = Policy.PagesToRead(random);
        for (var pageNumber = 1; pageNumber <= pages && !CapReached(scan); pageNumber++)
        {
            var page = await LoadAsync(() => scan.Site.SearchAsync(search, pageNumber, cancellationToken), cancellationToken);
            foreach (var summary in page.Jobs)
            {
                if (CapReached(scan))
                {
                    return;
                }

                if (await IsKnownAsync(scan.Site.Source, summary, cancellationToken))
                {
                    continue;
                }

                var job = JobPosting.Discover(scan.Site.Source, summary, search.Id, clock.GetUtcNow());
                db.Jobs.Add(job);
                await db.SaveChangesAsync(cancellationToken);
                scan.Added++;
                await ScreenAsync(scan, job, preferences, cancellationToken);
            }

            if (!page.HasNextPage)
            {
                return;
            }
        }
    }

    /// <summary>Screens on what the results page showed first, and opens the listing only if the job is still a candidate: fewer page loads, less risk.</summary>
    private async Task ScreenAsync(SiteScan scan, JobPosting job, JobPreferences preferences, CancellationToken cancellationToken)
    {
        if (job.DetailsFetchedAt is null)
        {
            if (JobScreener.Screen(job, preferences) is ScreeningResult.Rejected early)
            {
                job.ApplyScreening(early);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            var details = await LoadAsync(() => scan.Site.GetDetailsAsync(job.Url, cancellationToken), cancellationToken);
            job.ApplyDetails(details, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        job.ApplyScreening(JobScreener.Screen(job, preferences));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Every page load after the run's first waits a random, human-like pause.</summary>
    private async Task<T> LoadAsync<T>(Func<Task<T>> load, CancellationToken cancellationToken)
    {
        if (_anyPageLoaded)
        {
            await delay.WaitAsync(Policy.NextPageDelay(random), cancellationToken);
        }

        _anyPageLoaded = true;
        return await load();
    }

    private Task<bool> IsKnownAsync(JobSource source, JobSummary summary, CancellationToken cancellationToken)
    {
        var key = JobDedupe.Key(summary.Title, summary.Company);
        var since = clock.GetUtcNow() - Policy.RepostWindow;
        return db.Jobs.AnyAsync(
            j => (j.Source == source && j.ExternalId == summary.ExternalId) || (j.DedupeKey == key && j.DiscoveredAt >= since),
            cancellationToken);
    }

    private bool CapReached(SiteScan scan) => scan.Added >= Policy.MaxNewJobsPerSiteRun;

    private sealed class SiteScan(IJobSite site)
    {
        public IJobSite Site => site;
        public int Added { get; set; }
    }
}
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add `using LeaveNow.Core.Discovery;` and `using LeaveNow.Infrastructure.Discovery;` at the top, and add after the fixture-site block:

```csharp
        services.AddSingleton<IRandom, SystemRandom>();
        services.AddSingleton<IDelay, TaskDelay>();
        services.AddScoped<DiscoveryRunner>();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 45` (33 + 12 runner tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure tests/LeaveNow.Infrastructure.Tests
git commit -m "Discover, dedupe and screen new listings with human-like pacing"
```

---

### Task 7: Site failures and pauses

**Files:**
- Modify: `src/LeaveNow.Infrastructure/Discovery/DiscoveryRunner.cs` (replace)
- Create: `tests/LeaveNow.Infrastructure.Tests/Discovery/FakeBrowserSession.cs`
- Test: `tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryRunnerTests.cs` (pass the browser session; add six tests)

**Data shape:** Every page load now returns either its result or nothing. On any exception other than cancellation, the runner saves a debug capture labelled `<Site>-search` or `<Site>-details`, calls `SiteState.RecordProblem` with the adapter's `SiteProblem` (anything that isn't a `SiteProblemException` counts as `PageFailed`), saves, and logs. A failed search page ends that search; a failed listing leaves the job `Discovered` for the next run. A paused site (checked before every page load) stops being scanned for the rest of the run; a site already paused when the run starts is skipped, and an expired pause is cleared (`TryBeginScan`). Every good page load resets the failure count.

**Interfaces:**
- Consumes: `IBrowserSession.SaveDebugCaptureAsync` (Task 4), `SiteState.TryBeginScan`, `RecordSuccess`, `RecordProblem`, `IsPaused` (Task 2), everything from Task 6.
- Produces:
  - `DiscoveryRunner(LeaveNowDbContext db, IEnumerable<IJobSite> sites, IBrowserSession browser, IDelay delay, IRandom random, TimeProvider clock, IOptions<DiscoveryOptions> options, ILogger<DiscoveryRunner> logger)`
  - Test helper `FakeBrowserSession : IBrowserSession` with `List<string> DebugCaptures` and `List<Uri> LoginPagesOpened`; `PageAsync()` throws, because automated tests never open Chrome.

- [ ] **Step 1: Write the test helper and failing tests**

`tests/LeaveNow.Infrastructure.Tests/Discovery/FakeBrowserSession.cs`:

```csharp
using LeaveNow.Infrastructure.Browser;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class FakeBrowserSession : IBrowserSession
{
    public List<string> DebugCaptures { get; } = [];
    public List<Uri> LoginPagesOpened { get; } = [];

    public Task<IPage> PageAsync() => throw new NotSupportedException("Automated tests never open Chrome.");

    public Task<string?> SaveDebugCaptureAsync(string label, CancellationToken cancellationToken)
    {
        DebugCaptures.Add(label);
        return Task.FromResult<string?>($"debug/{label}");
    }

    public Task OpenLoginAsync(Uri loginUrl, CancellationToken cancellationToken)
    {
        LoginPagesOpened.Add(loginUrl);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
```

In `tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryRunnerTests.cs`, add this field after `_delay`:

```csharp
    private readonly FakeBrowserSession _browser = new();
```

replace the runner construction in `RunAsync` with:

```csharp
        var runner = new DiscoveryRunner(
            db, sites, _browser, _delay, new FixedRandom(random), _clock,
            MsOptions.Create(new DiscoveryOptions { Policy = policy ?? new DiscoveryPolicy() }),
            NullLogger<DiscoveryRunner>.Instance);
```

and add these members inside the class:

```csharp
    private async Task<SiteState> StateAsync(JobSource source)
    {
        await using var db = _db.Create();
        return await db.SiteStates.AsNoTracking().SingleAsync(s => s.Site == source);
    }

    [Fact]
    public async Task A_captcha_pauses_the_site_for_24_hours_and_stops_scanning_it()
    {
        await AddSearchAsync();
        await AddSearchAsync();
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { SearchProblem = SiteProblem.Captcha });

        await RunAsync([site]);

        Assert.Equal([1], site.PagesRequested);
        Assert.Equal(["LinkedIn-search"], _browser.DebugCaptures);
        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(SitePauseReason.Captcha, state.PauseReason);
        Assert.Equal(_clock.Now.AddHours(24), state.PausedUntil);
    }

    [Fact]
    public async Task The_login_page_pauses_the_site_until_the_user_resumes_it()
    {
        await AddSearchAsync();

        await RunAsync([new FixtureJobSite(JobSource.JobStreet, new SiteFixture { SearchProblem = SiteProblem.LoggedOut })]);

        var state = await StateAsync(JobSource.JobStreet);
        Assert.Equal(SitePauseReason.LoggedOut, state.PauseReason);
        Assert.Null(state.PausedUntil);
    }

    [Fact]
    public async Task Three_failed_page_loads_in_a_row_pause_the_site()
    {
        await AddSearchAsync();
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[Listing("1"), Listing("2"), Listing("3"), Listing("4")]] });

        await RunAsync([site]);

        var jobs = await JobsAsync();
        Assert.Equal(["1", "2", "3"], jobs.Select(j => j.ExternalId));
        Assert.All(jobs, job => Assert.Equal(JobStatus.Discovered, job.Status));
        Assert.Equal(3, site.DetailsRequested.Count);
        Assert.Equal(["LinkedIn-details", "LinkedIn-details", "LinkedIn-details"], _browser.DebugCaptures);
        Assert.Equal(SitePauseReason.RepeatedFailures, (await StateAsync(JobSource.LinkedIn)).PauseReason);
    }

    [Fact]
    public async Task A_paused_site_is_skipped_while_the_other_site_still_runs()
    {
        await AddSearchAsync();
        await using (var db = _db.Create())
        {
            var linkedInState = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedInState.RecordProblem(SiteProblem.Captcha, "Unusual activity", _clock.Now, new DiscoveryPolicy());
            await db.SaveChangesAsync();
        }

        var linkedIn = Site(JobSource.LinkedIn, [[Listing("1")]]);
        var jobStreet = Site(JobSource.JobStreet, [[Listing("2", title: "Data Engineer")]]);

        await RunAsync([linkedIn, jobStreet]);

        Assert.Empty(linkedIn.PagesRequested);
        Assert.Equal(["2"], (await JobsAsync()).Select(j => j.ExternalId));
    }

    [Fact]
    public async Task A_good_page_load_resets_the_failure_count()
    {
        await AddSearchAsync();
        var good = Listing("2", title: "Frontend Developer");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            Pages = [[Listing("1"), good]],
            Details = new() { [good.Url] = new JobDetails("Build UIs.", ApplyType.InSite) },
        });

        await RunAsync([site]);

        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(0, state.ConsecutiveFailures);
        Assert.Null(state.LastError);
        Assert.Null(state.PauseReason);
    }

    [Fact]
    public async Task An_unexpected_error_counts_as_a_failed_page_load()
    {
        await AddSearchAsync();

        await RunAsync([new BrokenJobSite()]);

        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(1, state.ConsecutiveFailures);
        Assert.Equal("PageFailed: Timeout 30000ms exceeded.", state.LastError);
        Assert.Null(state.PauseReason);
    }

    private sealed class BrokenJobSite : IJobSite
    {
        public JobSource Source => JobSource.LinkedIn;

        public Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken) =>
            throw new TimeoutException("Timeout 30000ms exceeded.");

        public Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken) =>
            throw new TimeoutException("Timeout 30000ms exceeded.");
    }
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~DiscoveryRunnerTests"`
Expected: build FAILS with "'DiscoveryRunner' does not contain a constructor that takes 8 arguments".

- [ ] **Step 3: Write the implementation**

Replace `src/LeaveNow.Infrastructure/Discovery/DiscoveryRunner.cs` with:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

/// <summary>
/// One discovery pass (design §4 steps 1-2). For each site that isn't paused: finish jobs a previous run left in
/// Discovered, then read 1-3 result pages per enabled saved search, store new listings, read each listing and screen
/// it. Every step is saved before the next page load, so after a crash or restart the next run carries on where this
/// one stopped. A failed page load is recorded on the site (design §7) and may pause it for the rest of the run.
/// </summary>
public sealed class DiscoveryRunner(
    LeaveNowDbContext db,
    IEnumerable<IJobSite> sites,
    IBrowserSession browser,
    IDelay delay,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options,
    ILogger<DiscoveryRunner> logger)
{
    private bool _anyPageLoaded;

    private DiscoveryPolicy Policy => options.Value.Policy;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var searches = await db.SavedSearches.AsNoTracking().Where(s => s.Enabled).OrderBy(s => s.Id).ToListAsync(cancellationToken);

        foreach (var site in sites)
        {
            var state = await db.SiteStates.SingleAsync(s => s.Site == site.Source, cancellationToken);
            if (!state.TryBeginScan(clock.GetUtcNow()))
            {
                logger.LogInformation("{Site} is paused ({Reason}); skipping it", site.Source, state.PauseReason);
                continue;
            }

            var scan = new SiteScan(site, state);
            await FinishPendingAsync(scan, preferences, cancellationToken);
            foreach (var search in searches.Where(s => s.Includes(site.Source)))
            {
                await ScanSearchAsync(scan, search, preferences, cancellationToken);
            }

            state.MarkScanned(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("{Site}: {Added} new listings", site.Source, scan.Added);
        }
    }

    private async Task FinishPendingAsync(SiteScan scan, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pending = await db.Jobs
            .Where(j => j.Source == scan.Site.Source && j.Status == JobStatus.Discovered)
            .OrderBy(j => j.Id)
            .ToListAsync(cancellationToken);
        foreach (var job in pending)
        {
            if (IsPaused(scan))
            {
                return;
            }

            await ScreenAsync(scan, job, preferences, cancellationToken);
        }
    }

    private async Task ScanSearchAsync(SiteScan scan, SavedSearch search, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pages = Policy.PagesToRead(random);
        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            if (IsPaused(scan) || CapReached(scan))
            {
                return;
            }

            var page = await LoadAsync(scan, "search", () => scan.Site.SearchAsync(search, pageNumber, cancellationToken), cancellationToken);
            if (page is null)
            {
                return;
            }

            foreach (var summary in page.Jobs)
            {
                if (IsPaused(scan) || CapReached(scan))
                {
                    return;
                }

                if (await IsKnownAsync(scan.Site.Source, summary, cancellationToken))
                {
                    continue;
                }

                var job = JobPosting.Discover(scan.Site.Source, summary, search.Id, clock.GetUtcNow());
                db.Jobs.Add(job);
                await db.SaveChangesAsync(cancellationToken);
                scan.Added++;
                await ScreenAsync(scan, job, preferences, cancellationToken);
            }

            if (!page.HasNextPage)
            {
                return;
            }
        }
    }

    /// <summary>Screens on what the results page showed first, and opens the listing only if the job is still a candidate: fewer page loads, less risk.</summary>
    private async Task ScreenAsync(SiteScan scan, JobPosting job, JobPreferences preferences, CancellationToken cancellationToken)
    {
        if (job.DetailsFetchedAt is null)
        {
            if (JobScreener.Screen(job, preferences) is ScreeningResult.Rejected early)
            {
                job.ApplyScreening(early);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            var details = await LoadAsync(scan, "details", () => scan.Site.GetDetailsAsync(job.Url, cancellationToken), cancellationToken);
            if (details is null)
            {
                return;
            }

            job.ApplyDetails(details, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        job.ApplyScreening(JobScreener.Screen(job, preferences));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// One page load, after a random, human-like pause (except the run's first). Returns null when the site reported a
    /// problem; the problem is then saved on the site with a debug capture, and may pause it.
    /// </summary>
    private async Task<T?> LoadAsync<T>(SiteScan scan, string what, Func<Task<T>> load, CancellationToken cancellationToken)
        where T : class
    {
        if (_anyPageLoaded)
        {
            await delay.WaitAsync(Policy.NextPageDelay(random), cancellationToken);
        }

        _anyPageLoaded = true;
        try
        {
            var result = await load();
            scan.State.RecordSuccess();
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var problem = exception is SiteProblemException siteProblem ? siteProblem.Problem : SiteProblem.PageFailed;
            var capture = await browser.SaveDebugCaptureAsync($"{scan.Site.Source}-{what}", cancellationToken);
            scan.State.RecordProblem(problem, exception.Message, clock.GetUtcNow(), Policy);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogWarning(exception, "{Site} {What} page failed ({Problem}); debug capture: {Capture}", scan.Site.Source, what, problem, capture ?? "none");
            return null;
        }
    }

    private Task<bool> IsKnownAsync(JobSource source, JobSummary summary, CancellationToken cancellationToken)
    {
        var key = JobDedupe.Key(summary.Title, summary.Company);
        var since = clock.GetUtcNow() - Policy.RepostWindow;
        return db.Jobs.AnyAsync(
            j => (j.Source == source && j.ExternalId == summary.ExternalId) || (j.DedupeKey == key && j.DiscoveredAt >= since),
            cancellationToken);
    }

    private bool IsPaused(SiteScan scan) => scan.State.IsPaused(clock.GetUtcNow());

    private bool CapReached(SiteScan scan) => scan.Added >= Policy.MaxNewJobsPerSiteRun;

    private sealed class SiteScan(IJobSite site, SiteState state)
    {
        public IJobSite Site => site;
        public SiteState State => state;
        public int Added { get; set; }
    }
}
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 51` (45 + 6 failure tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure tests/LeaveNow.Infrastructure.Tests
git commit -m "Pause sites on CAPTCHA, logout or repeated failures and keep debug captures"
```

---

### Task 8: Scheduling and Hangfire wiring

**Files:**
- Create: `src/LeaveNow.Infrastructure/Browser/BrowserQueue.cs`
- Create: `src/LeaveNow.Infrastructure/Discovery/DiscoveryJobs.cs`
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Modify: `src/LeaveNow.Api/Program.cs` (replace)
- Modify: `src/LeaveNow.Api/appsettings.json` (add the `Discovery` section)
- Modify: `tests/LeaveNow.Api.Tests/ApiFactory.cs` (replace)
- Modify: `README.md` (Background jobs)
- Test: `tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryJobsTests.cs`
- Test: `tests/LeaveNow.Infrastructure.Tests/Discovery/BrowserQueueTests.cs`
- Test: `tests/LeaveNow.Api.Tests/DiscoveryScheduleTests.cs`

**Data shape:** One Hangfire recurring job, ID `discovery`, cron `*/15 * * * *`, calling `DiscoveryJobs.TickAsync` on the `browser` queue. The tick reads the `ScanSchedule` row and scans only when it is due; every scan (tick or **Scan now**) records `LastStartedAt`, runs the runner, and in a `finally` records `LastFinishedAt` and `NextScanAt = now + NextScanDelay` (2-4 h). `Discovery:AutoScan` decides at startup whether the recurring job exists: `AddOrUpdate` when true, `RemoveIfExists` when false, so registration is idempotent both ways. Every public instance method of a `*Jobs` class that drives the browser carries `[Queue("browser")]` and `[AutomaticRetry(Attempts = 0)]`; a reflection test enforces it.

**Interfaces:**
- Consumes: `DiscoveryRunner` (Task 7), `ScanSchedule`, `DiscoveryPolicy.NextScanDelay`, `IRandom` (Task 2), `DiscoveryOptions` (Task 5), `FakeBrowserSession`, `RecordingDelay` (Tasks 6-7).
- Produces:
  - `BrowserQueue.Name = "browser"`
  - `DiscoveryJobs(LeaveNowDbContext db, DiscoveryRunner runner, IRandom random, TimeProvider clock, IOptions<DiscoveryOptions> options)` with `const string RecurringJobId = "discovery"`, `const string TickCron = "*/15 * * * *"`, `Task TickAsync(CancellationToken)`, `Task ScanNowAsync(CancellationToken)`, `static void Register(IRecurringJobManager recurringJobs, bool autoScan)` (scoped)
  - `ApiFactory(IReadOnlyDictionary<string, string?>? settings = null)`: tests can override configuration; `Discovery:AutoScan` defaults to `false` in tests.

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Infrastructure.Tests/Discovery/DiscoveryJobsTests.cs`:

```csharp
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class DiscoveryJobsTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly FixtureJobSite _site = new(JobSource.LinkedIn, new SiteFixture
    {
        Pages = [[new JobSummary("1", "Backend Developer", "Acme", null, "https://jobs.example/1", null, null)]],
        Details = new() { ["https://jobs.example/1"] = new JobDetails("Build APIs.", ApplyType.InSite) },
    });

    public void Dispose() => _db.Dispose();

    private async Task AddSearchAndScheduleAsync(TimeSpan? nextScanIn)
    {
        await using var db = _db.Create();
        db.SavedSearches.Add(new SavedSearch { Keywords = "Backend" });
        if (nextScanIn is { } wait)
        {
            (await db.ScanSchedules.SingleAsync()).Finished(_clock.Now, wait);
        }

        await db.SaveChangesAsync();
    }

    private async Task RunAsync(Func<DiscoveryJobs, Task> job)
    {
        await using var db = _db.Create();
        var options = MsOptions.Create(new DiscoveryOptions());
        var random = new FixedRandom(0.5);
        var runner = new DiscoveryRunner(
            db, [_site], new FakeBrowserSession(), new RecordingDelay(), random, _clock, options, NullLogger<DiscoveryRunner>.Instance);
        await job(new DiscoveryJobs(db, runner, random, _clock, options));
    }

    private async Task<ScanSchedule> ScheduleAsync()
    {
        await using var db = _db.Create();
        return await db.ScanSchedules.AsNoTracking().SingleAsync();
    }

    [Fact]
    public async Task The_tick_scans_when_due_and_schedules_the_next_scan_2_to_4_hours_later()
    {
        await AddSearchAndScheduleAsync(nextScanIn: null);

        await RunAsync(jobs => jobs.TickAsync(CancellationToken.None));

        Assert.Equal([1], _site.PagesRequested);
        var schedule = await ScheduleAsync();
        Assert.Equal(_clock.Now, schedule.LastStartedAt);
        Assert.Equal(_clock.Now, schedule.LastFinishedAt);
        Assert.Equal(_clock.Now.AddHours(3), schedule.NextScanAt);
    }

    [Fact]
    public async Task The_tick_does_nothing_before_the_next_scan_is_due()
    {
        await AddSearchAndScheduleAsync(nextScanIn: TimeSpan.FromHours(3));
        _clock.Advance(TimeSpan.FromHours(2));

        await RunAsync(jobs => jobs.TickAsync(CancellationToken.None));

        Assert.Empty(_site.PagesRequested);
        Assert.Null((await ScheduleAsync()).LastStartedAt);
    }

    [Fact]
    public async Task Scan_now_runs_even_when_no_scan_is_due()
    {
        await AddSearchAndScheduleAsync(nextScanIn: TimeSpan.FromHours(3));

        await RunAsync(jobs => jobs.ScanNowAsync(CancellationToken.None));

        Assert.Equal([1], _site.PagesRequested);
    }
}
```

`tests/LeaveNow.Infrastructure.Tests/Discovery/BrowserQueueTests.cs`:

```csharp
using System.Reflection;
using Hangfire;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public class BrowserQueueTests
{
    /// <summary>
    /// Chrome locks its profile folder, so every job that drives the browser must run on the single-worker browser
    /// queue, and a failed browser job must not retry on its own (a retry is another round of page loads).
    /// </summary>
    [Fact]
    public void Every_browser_job_runs_on_the_browser_queue_without_automatic_retries()
    {
        var browserJobMethods = typeof(DiscoveryJobs).Assembly.GetTypes()
            .Where(type => type.IsPublic && type.Name.EndsWith("Jobs", StringComparison.Ordinal))
            .Where(type => type.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Any(parameter => parameter.ParameterType == typeof(IBrowserSession) || parameter.ParameterType == typeof(DiscoveryRunner)))
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .ToList();

        Assert.NotEmpty(browserJobMethods);
        Assert.All(browserJobMethods, method =>
        {
            Assert.Equal(BrowserQueue.Name, method.GetCustomAttribute<QueueAttribute>()?.Queue);
            Assert.Equal(0, method.GetCustomAttribute<AutomaticRetryAttribute>()?.Attempts);
        });
    }
}
```

`tests/LeaveNow.Api.Tests/DiscoveryScheduleTests.cs`:

```csharp
using Hangfire;
using Hangfire.Storage;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LeaveNow.Api.Tests;

public class DiscoveryScheduleTests
{
    [Fact]
    public void Startup_registers_one_discovery_tick_and_another_startup_does_not_add_a_second()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?> { ["Discovery:AutoScan"] = "true" });

        DiscoveryJobs.Register(factory.Services.GetRequiredService<IRecurringJobManager>(), autoScan: true);

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();
        var tick = Assert.Single(connection.GetRecurringJobs(), job => job.Id == DiscoveryJobs.RecurringJobId);
        Assert.Equal(DiscoveryJobs.TickCron, tick.Cron);
        Assert.Equal(nameof(DiscoveryJobs.TickAsync), tick.Job.Method.Name);
    }

    [Fact]
    public void With_auto_scan_off_there_is_no_discovery_tick()
    {
        using var factory = new ApiFactory();

        using var connection = factory.Services.GetRequiredService<JobStorage>().GetConnection();

        Assert.DoesNotContain(connection.GetRecurringJobs(), job => job.Id == DiscoveryJobs.RecurringJobId);
    }

    [Fact]
    public void The_discovery_policy_can_be_tuned_from_configuration()
    {
        using var factory = new ApiFactory(new Dictionary<string, string?>
        {
            ["Discovery:Policy:MaxNewJobsPerSiteRun"] = "5",
            ["Discovery:Policy:MinPageDelay"] = "00:00:07",
        });

        var policy = factory.Services.GetRequiredService<IOptions<DiscoveryOptions>>().Value.Policy;

        Assert.Equal(5, policy.MaxNewJobsPerSiteRun);
        Assert.Equal(TimeSpan.FromSeconds(7), policy.MinPageDelay);
        Assert.Equal(3, policy.MaxResultPages);
    }
}
```

Replace `tests/LeaveNow.Api.Tests/ApiFactory.cs` with:

```csharp
using LeaveNow.Api.Security;
using LeaveNow.Core.Profiles;
using LeaveNow.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LeaveNow.Api.Tests;

/// <summary>
/// The real API on its own fresh Postgres database and temp folder, with the resume parser faked and automatic scans
/// off (a scan starting on its own would race the test). <paramref name="settings"/> overrides configuration keys.
/// </summary>
public sealed class ApiFactory(IReadOnlyDictionary<string, string?>? settings = null) : WebApplicationFactory<Program>
{
    private readonly string _connectionString = TestPostgres.CreateDatabase();

    public string DataDirectory { get; } = Directory.CreateTempSubdirectory("leavenow-tests-").FullName;

    public FakeResumeParser ResumeParser { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:LeaveNow", _connectionString);
        builder.UseSetting("Storage:DataDirectory", DataDirectory);
        builder.UseSetting("Discovery:AutoScan", "false");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IResumeParser>();
            services.AddSingleton<IResumeParser>(ResumeParser);
        });
    }

    /// <summary>A client that sends the header the real frontend sends.</summary>
    public HttpClient CreateAppClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(RequireAppHeaderFilter.HeaderName, RequireAppHeaderFilter.HeaderValue);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        // WebApplicationFactory runs this more than once per instance, so both steps must tolerate a second run.
        TestPostgres.DropDatabase(_connectionString);
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~DiscoveryJobsTests|FullyQualifiedName~BrowserQueueTests"`
Expected: build FAILS with "The type or namespace name 'DiscoveryJobs' could not be found" and "The name 'BrowserQueue' does not exist in the current context".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Infrastructure/Browser/BrowserQueue.cs`:

```csharp
namespace LeaveNow.Infrastructure.Browser;

/// <summary>The Hangfire queue whose single worker runs every job that drives Chrome (design §4 Rules).</summary>
public static class BrowserQueue
{
    public const string Name = "browser";
}
```

`src/LeaveNow.Infrastructure/Discovery/DiscoveryJobs.cs`:

```csharp
using Hangfire;
using LeaveNow.Core.Discovery;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

/// <summary>
/// Hangfire entry points for discovery. The recurring tick fires every 15 minutes and scans only when
/// <see cref="ScanSchedule"/> says a scan is due, so the gap between scans is random (2-4 h) while the Hangfire
/// registration stays one fixed cron entry. Retries are off: the next scan is the retry.
/// </summary>
public sealed class DiscoveryJobs(
    LeaveNowDbContext db,
    DiscoveryRunner runner,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options)
{
    public const string RecurringJobId = "discovery";
    public const string TickCron = "*/15 * * * *";

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.SingleAsync(cancellationToken);
        if (schedule.IsDue(clock.GetUtcNow()))
        {
            await ScanAsync(schedule, cancellationToken);
        }
    }

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task ScanNowAsync(CancellationToken cancellationToken) =>
        await ScanAsync(await db.ScanSchedules.SingleAsync(cancellationToken), cancellationToken);

    /// <summary>Runs at every startup. AddOrUpdate is keyed by the ID, so restarts never add a second schedule.</summary>
    public static void Register(IRecurringJobManager recurringJobs, bool autoScan)
    {
        if (autoScan)
        {
            recurringJobs.AddOrUpdate<DiscoveryJobs>(RecurringJobId, jobs => jobs.TickAsync(CancellationToken.None), TickCron);
        }
        else
        {
            recurringJobs.RemoveIfExists(RecurringJobId);
        }
    }

    private async Task ScanAsync(ScanSchedule schedule, CancellationToken cancellationToken)
    {
        schedule.Started(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            await runner.RunAsync(cancellationToken);
        }
        finally
        {
            schedule.Finished(clock.GetUtcNow(), options.Value.Policy.NextScanDelay(random));
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add after `services.AddScoped<DiscoveryRunner>();`:

```csharp
        services.AddScoped<DiscoveryJobs>();
```

Replace `src/LeaveNow.Api/Program.cs` with:

```csharp
using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.PostgreSql;
using LeaveNow.Api.Endpoints;
using LeaveNow.Api.Security;
using LeaveNow.Infrastructure;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.PostConfigure<StorageOptions>(options =>
    options.DataDirectory = Path.GetFullPath(options.DataDirectory, builder.Environment.ContentRootPath));

builder.Services.AddHangfire(config => config
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(
        options => options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("LeaveNow")),
        new PostgreSqlStorageOptions
        {
            SchemaName = "hangfire",
            // Workers wake on LISTEN/NOTIFY instead of polling every 15 s, so Scan now and the login window start at once.
            EnableLongPolling = true,
            // A scan can outlast the 30-minute invisibility timeout; keep the job claimed while it runs so no second worker takes it.
            UseSlidingInvisibilityTimeout = true,
        }));

// General work (scoring, tailoring, Telegram) runs on several workers.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "general";
    options.Queues = ["default"];
});
// Browser work (scanning, the login window, page captures) shares one Chrome profile, so exactly one runs at a time.
builder.Services.AddHangfireServer(options =>
{
    options.ServerName = "browser";
    options.Queues = [BrowserQueue.Name];
    options.WorkerCount = 1;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>().Database.Migrate();
}

DiscoveryJobs.Register(
    app.Services.GetRequiredService<IRecurringJobManager>(),
    app.Services.GetRequiredService<IOptions<DiscoveryOptions>>().Value.AutoScan);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Hangfire's default authorization only allows requests from this PC.
app.MapHangfireDashboard("/hangfire");

var api = app.MapGroup("/api").AddEndpointFilter<RequireAppHeaderFilter>();

api.MapGet("/health", async (LeaveNowDbContext db) =>
    Results.Ok(new { status = "ok", database = await db.Database.CanConnectAsync() ? "ok" : "unreachable" }));

api.MapProfileEndpoints();
api.MapPreferencesEndpoints();
api.MapSavedSearchEndpoints();
api.MapAnswerBankEndpoints();

app.Run();

/// <summary>Exposed for WebApplicationFactory in LeaveNow.Api.Tests.</summary>
public partial class Program;
```

In `src/LeaveNow.Api/appsettings.json`, add after the `Pipeline` section:

```json
  "Discovery": {
    "AutoScan": true
  },
```

In `README.md`, replace the line

```markdown
- `browser`: the `browser` queue, with **one** worker, so only one Playwright job uses the Chrome profile at a time. Put every scrape and apply job on this queue.
```

with

```markdown
- `browser`: the `browser` queue, with **one** worker, so only one Playwright job uses the Chrome profile at a time. Scans, the login window and page captures run here. Every job class that drives the browser marks its methods `[Queue(BrowserQueue.Name)]` and `[AutomaticRetry(Attempts = 0)]`; `BrowserQueueTests` fails if one doesn't.

Discovery is the recurring job `discovery`. It fires every 15 minutes and scans only when the next scan is due, 2 to 4 hours (at random) after the last one finished. **Scan now** on the Jobs page queues a scan at once. Set `"Discovery": { "AutoScan": false }` to stop automatic scans; startup then removes the recurring job. Pacing and pause limits live in `src/LeaveNow.Core/Discovery/DiscoveryPolicy.cs` and can be overridden under `Discovery:Policy`, for example `"MaxNewJobsPerSiteRun": 10`.
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 55` (51 + 3 job tests + 1 queue test).

Run: `dotnet test tests/LeaveNow.Api.Tests`
Expected: `Passed!  - Failed: 0, Passed: 20` (17 + 3 schedule tests). If tests hang or Hangfire logs LISTEN errors after enabling long polling, the Hangfire.PostgreSql version doesn't support it here: replace `EnableLongPolling = true` with `QueuePollInterval = TimeSpan.FromSeconds(2)` and rerun.

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure src/LeaveNow.Api tests/LeaveNow.Infrastructure.Tests tests/LeaveNow.Api.Tests README.md
git commit -m "Schedule discovery every 2-4 hours on the browser queue"
```

---

### Task 9: Jobs, discovery and sites API, and the login window job

**Files:**
- Create: `src/LeaveNow.Infrastructure/Browser/BrowserJobs.cs`
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Create: `src/LeaveNow.Api/Endpoints/JobEndpoints.cs`
- Create: `src/LeaveNow.Api/Endpoints/DiscoveryEndpoints.cs`
- Create: `src/LeaveNow.Api/Endpoints/SiteEndpoints.cs`
- Modify: `src/LeaveNow.Api/Program.cs` (map them)
- Create: `tests/LeaveNow.Api.Tests/RecordingJobClient.cs`
- Modify: `tests/LeaveNow.Api.Tests/ApiFactory.cs` (replace the Hangfire client with the recorder)
- Test: `tests/LeaveNow.Infrastructure.Tests/Browser/BrowserJobsTests.cs`
- Test: `tests/LeaveNow.Api.Tests/JobEndpointsTests.cs`
- Test: `tests/LeaveNow.Api.Tests/DiscoveryAndSiteEndpointsTests.cs`

**Data shape:**
- `JobListItem(int Id, JobSource Source, string Title, string Company, string? Location, string? SalaryText, DateTimeOffset? PostedAt, DateTimeOffset DiscoveredAt, JobStatus Status, string? RejectReason, string Url)`: newest `DiscoveredAt` first, at most 200, optionally filtered by `?status=` (case-insensitive name; anything else is a 400 with `errors.status`).
- `DiscoveryStatus(bool AutoScan, DateTimeOffset? NextScanAt, DateTimeOffset? LastStartedAt, DateTimeOffset? LastFinishedAt)`.
- `SiteResponse(JobSource Site, string DisplayName, bool IsPaused, SitePauseReason? PauseReason, DateTimeOffset? PausedUntil, int ConsecutiveFailures, string? LastError, DateTimeOffset? LastScanAt, bool DryRunOnly)`, in `JobSource` order.
- `{site}` in a route is a `JobSource` name, case-insensitive; an unknown name is a 404.
- Queuing endpoints return `202 Accepted` with no body.

| Method | Path | Does |
|---|---|---|
| GET | `/api/jobs?status=` | List jobs |
| GET | `/api/discovery` | Schedule and auto-scan flag |
| POST | `/api/discovery/scan` | Queue `DiscoveryJobs.ScanNowAsync` |
| GET | `/api/sites` | Both sites' state |
| POST | `/api/sites/{site}/resume` | `SiteState.Resume()`, returns the site |
| POST | `/api/sites/{site}/login` | Queue `BrowserJobs.OpenLoginAsync(site)` |

**Interfaces:**
- Consumes: `IBrowserSession.OpenLoginAsync` (Task 4), `JobSites.All` (Task 5), `DiscoveryJobs` (Task 8), `SiteState`, `ScanSchedule` (Task 2), `ApiFactory` (Task 8).
- Produces:
  - `BrowserJobs(IBrowserSession browser)` with `Task OpenLoginAsync(JobSource site, CancellationToken cancellationToken)` (scoped, browser queue)
  - `JobEndpoints.JobListItem`, `JobEndpoints.PageSize = 200`, `MapJobEndpoints`
  - `DiscoveryEndpoints.DiscoveryStatus`, `MapDiscoveryEndpoints`
  - `SiteEndpoints.SiteResponse`, `MapSiteEndpoints`
  - Test helper `RecordingJobClient : IBackgroundJobClient` with `List<Job> Created`; `ApiFactory.Jobs` exposes it.

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Infrastructure.Tests/Browser/BrowserJobsTests.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Tests.Discovery;

namespace LeaveNow.Infrastructure.Tests.Browser;

public class BrowserJobsTests
{
    [Fact]
    public async Task Opens_the_sites_login_page_for_the_user()
    {
        var browser = new FakeBrowserSession();

        await new BrowserJobs(browser).OpenLoginAsync(JobSource.LinkedIn, CancellationToken.None);

        Assert.Equal([JobSites.All[JobSource.LinkedIn].LoginUrl], browser.LoginPagesOpened);
    }
}
```

`tests/LeaveNow.Api.Tests/RecordingJobClient.cs`:

```csharp
using Hangfire;
using Hangfire.Common;
using Hangfire.States;

namespace LeaveNow.Api.Tests;

/// <summary>Records queued Hangfire jobs instead of running them, so endpoint tests never start Chrome.</summary>
public sealed class RecordingJobClient : IBackgroundJobClient
{
    public List<Job> Created { get; } = [];

    public string Create(Job job, IState state)
    {
        Created.Add(job);
        return Created.Count.ToString();
    }

    public bool ChangeState(string jobId, IState state, string expectedState) => true;
}
```

In `tests/LeaveNow.Api.Tests/ApiFactory.cs`, add `using Hangfire;` at the top, add this property after `ResumeParser`:

```csharp
    public RecordingJobClient Jobs { get; } = new();
```

and inside `builder.ConfigureServices(services => { ... })`, after the resume parser lines, add:

```csharp
            services.RemoveAll<IBackgroundJobClient>();
            services.AddSingleton<IBackgroundJobClient>(Jobs);
```

`tests/LeaveNow.Api.Tests/JobEndpointsTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class JobEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public JobEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
        var search = new SavedSearch { Keywords = "Backend" };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();

        var older = JobPosting.Discover(
            JobSource.LinkedIn,
            new JobSummary("1", "Backend Developer", "Acme", "Kuala Lumpur", "https://www.linkedin.com/jobs/view/1", "RM 9,000 - 11,000 per month", null),
            search.Id,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        older.MoveTo(JobStatus.Screened);
        var newer = JobPosting.Discover(
            JobSource.JobStreet,
            new JobSummary("2", "Senior Engineer", "Globex", null, "https://my.jobstreet.com/job/2", null, null),
            search.Id,
            new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        newer.Reject("Excluded company: Globex");
        db.Jobs.AddRange(older, newer);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Lists_jobs_newest_first_with_what_the_jobs_page_shows()
    {
        await SeedAsync();

        var jobs = (await _client.GetFromJsonAsync<List<JobEndpoints.JobListItem>>("/api/jobs", TestJson.Options))!;

        Assert.Equal(["Senior Engineer", "Backend Developer"], jobs.Select(job => job.Title));
        Assert.Equal(JobSource.JobStreet, jobs[0].Source);
        Assert.Equal(JobStatus.Rejected, jobs[0].Status);
        Assert.Equal("Excluded company: Globex", jobs[0].RejectReason);
        Assert.Equal("Kuala Lumpur", jobs[1].Location);
        Assert.Equal("RM 9,000 - 11,000 per month", jobs[1].SalaryText);
        Assert.Equal("https://www.linkedin.com/jobs/view/1", jobs[1].Url);
        Assert.Equal(JobStatus.Screened, jobs[1].Status);
    }

    [Fact]
    public async Task Filters_by_status_ignoring_case()
    {
        await SeedAsync();

        var jobs = await _client.GetFromJsonAsync<List<JobEndpoints.JobListItem>>("/api/jobs?status=rejected", TestJson.Options);

        Assert.Equal("Senior Engineer", Assert.Single(jobs!).Title);
    }

    [Fact]
    public async Task Rejects_an_unknown_status()
    {
        var response = await _client.GetAsync("/api/jobs?status=Hired");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options);
        Assert.Contains("status", problem!.Errors.Keys);
    }
}
```

`tests/LeaveNow.Api.Tests/DiscoveryAndSiteEndpointsTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Api.Tests;

public sealed class DiscoveryAndSiteEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public DiscoveryAndSiteEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task<List<SiteEndpoints.SiteResponse>> SitesAsync() =>
        (await _client.GetFromJsonAsync<List<SiteEndpoints.SiteResponse>>("/api/sites", TestJson.Options))!;

    [Fact]
    public async Task Discovery_status_reports_auto_scan_and_the_schedule()
    {
        var status = await _client.GetFromJsonAsync<DiscoveryEndpoints.DiscoveryStatus>("/api/discovery", TestJson.Options);

        Assert.False(status!.AutoScan);
        Assert.Null(status.NextScanAt);
        Assert.Null(status.LastFinishedAt);
    }

    [Fact]
    public async Task Scan_now_queues_a_scan()
    {
        var response = await _client.PostAsync("/api/discovery/scan", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(DiscoveryJobs), job.Type);
        Assert.Equal(nameof(DiscoveryJobs.ScanNowAsync), job.Method.Name);
    }

    [Fact]
    public async Task Scan_now_needs_the_app_header()
    {
        var response = await _factory.CreateClient().PostAsync("/api/discovery/scan", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_factory.Jobs.Created);
    }

    [Fact]
    public async Task Sites_start_active_and_dry_run_only()
    {
        var sites = await SitesAsync();

        Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], sites.Select(site => site.Site));
        Assert.Equal(["LinkedIn", "JobStreet"], sites.Select(site => site.DisplayName));
        Assert.All(sites, site =>
        {
            Assert.False(site.IsPaused);
            Assert.True(site.DryRunOnly);
            Assert.Null(site.LastScanAt);
        });
    }

    [Fact]
    public async Task Resume_unpauses_a_logged_out_site()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LeaveNowDbContext>();
            var linkedIn = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedIn.RecordProblem(SiteProblem.LoggedOut, "Login page shown", DateTimeOffset.UtcNow, new DiscoveryPolicy());
            await db.SaveChangesAsync();
        }

        var paused = (await SitesAsync()).Single(site => site.Site == JobSource.LinkedIn);
        Assert.True(paused.IsPaused);
        Assert.Equal(SitePauseReason.LoggedOut, paused.PauseReason);
        Assert.Equal("LoggedOut: Login page shown", paused.LastError);

        var response = await _client.PostAsync("/api/sites/linkedin/resume", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resumed = await response.Content.ReadFromJsonAsync<SiteEndpoints.SiteResponse>(TestJson.Options);
        Assert.False(resumed!.IsPaused);
        Assert.Null(resumed.PauseReason);
        Assert.False((await SitesAsync()).Single(site => site.Site == JobSource.LinkedIn).IsPaused);
    }

    [Fact]
    public async Task Login_queues_the_login_window_for_that_site()
    {
        var response = await _client.PostAsync("/api/sites/JobStreet/login", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(BrowserJobs), job.Type);
        Assert.Equal(nameof(BrowserJobs.OpenLoginAsync), job.Method.Name);
        Assert.Equal(JobSource.JobStreet, job.Args[0]);
    }

    [Fact]
    public async Task An_unknown_site_is_not_found()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/sites/monster/resume", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.PostAsync("/api/sites/monster/login", null)).StatusCode);
        Assert.Empty(_factory.Jobs.Created);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~BrowserJobsTests"`, then `dotnet test tests/LeaveNow.Api.Tests`
Expected: both builds FAIL, with "The type or namespace name 'BrowserJobs' could not be found" and, for the API tests, "The type or namespace name 'JobEndpoints' could not be found".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Infrastructure/Browser/BrowserJobs.cs`:

```csharp
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Browser;

public sealed class BrowserJobs(IBrowserSession browser)
{
    /// <summary>
    /// Opens the site's login page in LeaveNow's Chrome and holds the browser worker until the user closes the window
    /// (design §4 Rules: the user logs in by hand; LeaveNow never sees, stores or types the password).
    /// </summary>
    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public Task OpenLoginAsync(JobSource site, CancellationToken cancellationToken) =>
        browser.OpenLoginAsync(JobSites.All[site].LoginUrl, cancellationToken);
}
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add after `services.AddScoped<DiscoveryJobs>();`:

```csharp
        services.AddScoped<BrowserJobs>();
```

`src/LeaveNow.Api/Endpoints/JobEndpoints.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class JobEndpoints
{
    public const int PageSize = 200;

    public sealed record JobListItem(
        int Id,
        JobSource Source,
        string Title,
        string Company,
        string? Location,
        string? SalaryText,
        DateTimeOffset? PostedAt,
        DateTimeOffset DiscoveredAt,
        JobStatus Status,
        string? RejectReason,
        string Url);

    public static RouteGroupBuilder MapJobEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/jobs", List);
        return api;
    }

    private static async Task<IResult> List(string? status, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var jobs = db.Jobs.AsNoTracking();
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<JobStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return Results.ValidationProblem(new ValidationErrors { { "status", $"Unknown status '{status}'." } });
            }

            jobs = jobs.Where(job => job.Status == parsed);
        }

        return Results.Ok(await jobs
            .OrderByDescending(job => job.DiscoveredAt)
            .ThenByDescending(job => job.Id)
            .Take(PageSize)
            .Select(job => new JobListItem(
                job.Id, job.Source, job.Title, job.Company, job.Location, job.SalaryText, job.PostedAt,
                job.DiscoveredAt, job.Status, job.RejectReason, job.Url))
            .ToListAsync(cancellationToken));
    }
}
```

`src/LeaveNow.Api/Endpoints/DiscoveryEndpoints.cs`:

```csharp
using Hangfire;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Api.Endpoints;

public static class DiscoveryEndpoints
{
    public sealed record DiscoveryStatus(bool AutoScan, DateTimeOffset? NextScanAt, DateTimeOffset? LastStartedAt, DateTimeOffset? LastFinishedAt);

    public static RouteGroupBuilder MapDiscoveryEndpoints(this RouteGroupBuilder api)
    {
        var discovery = api.MapGroup("/discovery");
        discovery.MapGet("", Get);
        discovery.MapPost("/scan", ScanNow);
        return api;
    }

    private static async Task<IResult> Get(LeaveNowDbContext db, IOptions<DiscoveryOptions> options, CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.AsNoTracking().SingleAsync(cancellationToken);
        return Results.Ok(new DiscoveryStatus(options.Value.AutoScan, schedule.NextScanAt, schedule.LastStartedAt, schedule.LastFinishedAt));
    }

    private static IResult ScanNow(IBackgroundJobClient jobs)
    {
        jobs.Enqueue<DiscoveryJobs>(discovery => discovery.ScanNowAsync(CancellationToken.None));
        return Results.Accepted();
    }
}
```

`src/LeaveNow.Api/Endpoints/SiteEndpoints.cs`:

```csharp
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class SiteEndpoints
{
    public sealed record SiteResponse(
        JobSource Site,
        string DisplayName,
        bool IsPaused,
        SitePauseReason? PauseReason,
        DateTimeOffset? PausedUntil,
        int ConsecutiveFailures,
        string? LastError,
        DateTimeOffset? LastScanAt,
        bool DryRunOnly);

    public static RouteGroupBuilder MapSiteEndpoints(this RouteGroupBuilder api)
    {
        var sites = api.MapGroup("/sites");
        sites.MapGet("", List);
        sites.MapPost("/{site}/resume", Resume);
        sites.MapPost("/{site}/login", OpenLogin);
        return api;
    }

    private static async Task<IResult> List(LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var states = await db.SiteStates.AsNoTracking().ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return Results.Ok(states.OrderBy(state => state.Site).Select(state => ToResponse(state, now)).ToList());
    }

    private static async Task<IResult> Resume(string site, LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!TryParseSite(site, out var source) || await db.SiteStates.FindAsync([source], cancellationToken) is not { } state)
        {
            return Results.NotFound();
        }

        state.Resume();
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(state, clock.GetUtcNow()));
    }

    private static IResult OpenLogin(string site, IBackgroundJobClient jobs)
    {
        if (!TryParseSite(site, out var source))
        {
            return Results.NotFound();
        }

        jobs.Enqueue<BrowserJobs>(browser => browser.OpenLoginAsync(source, CancellationToken.None));
        return Results.Accepted();
    }

    private static bool TryParseSite(string value, out JobSource source) =>
        Enum.TryParse(value, ignoreCase: true, out source) && Enum.IsDefined(source);

    private static SiteResponse ToResponse(SiteState state, DateTimeOffset now) => new(
        state.Site,
        JobSites.All[state.Site].DisplayName,
        state.IsPaused(now),
        state.PauseReason,
        state.PausedUntil,
        state.ConsecutiveFailures,
        state.LastError,
        state.LastScanAt,
        state.DryRunOnly);
}
```

In `src/LeaveNow.Api/Program.cs`, add after `api.MapAnswerBankEndpoints();`:

```csharp
api.MapJobEndpoints();
api.MapDiscoveryEndpoints();
api.MapSiteEndpoints();
```

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 56` (55 + 1 login job test; `BrowserQueueTests` now also checks `BrowserJobs`).

Run: `dotnet test tests/LeaveNow.Api.Tests`
Expected: `Passed!  - Failed: 0, Passed: 30` (20 + 3 job list + 7 discovery and site tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure src/LeaveNow.Api tests/LeaveNow.Infrastructure.Tests tests/LeaveNow.Api.Tests
git commit -m "Add jobs, discovery and site endpoints and the login window job"
```

---

### Task 10: Page capture tool for the site adapters

**Files:**
- Create: `src/LeaveNow.Infrastructure/Capture/CaptureKind.cs`
- Create: `src/LeaveNow.Infrastructure/Capture/CaptureScrubber.cs`
- Create: `src/LeaveNow.Infrastructure/Capture/CaptureStore.cs`
- Create: `src/LeaveNow.Infrastructure/Capture/CaptureJobs.cs`
- Create: `src/LeaveNow.Infrastructure/Options/CaptureOptions.cs`
- Modify: `src/LeaveNow.Infrastructure/DependencyInjection.cs`
- Create: `src/LeaveNow.Api/Endpoints/CaptureEndpoints.cs`
- Modify: `src/LeaveNow.Api/Program.cs` (map it in Development only)
- Modify: `README.md` (new section)
- Test: `tests/LeaveNow.Infrastructure.Tests/Capture/CaptureScrubberTests.cs`
- Test: `tests/LeaveNow.Infrastructure.Tests/Capture/CaptureStoreTests.cs`
- Test: `tests/LeaveNow.Api.Tests/CaptureEndpointsTests.cs`

**Data shape:**
- `CaptureKind { SearchResults, JobDetails, Other }`.
- `PersonalTerm(string Label, Regex Pattern)`: one piece of the user's personal data and how to find it, labelled without repeating it ("full name", "name part 1", "email", "email name", "phone", "LinkedIn profile", "extra term"). Built from the profile's `ContactInfo` plus `Capture:ExtraTerms`.
- `ScrubResult(string Html, IReadOnlyList<string> Leftovers)`: the scrubbed page and the labels of any personal term still found after decoding HTML entities, URL escapes and `\uXXXX` JSON escapes.
- A capture named `<site>-<kind>-<yyyyMMdd-HHmmss UTC>` is written to `<DataDirectory>/captures/raw/` as `.html`, `.png` and `.json` (`{ site, kind, url, capturedAt }`), and, only when nothing is left over, to `<DataDirectory>/captures/scrubbed/` as `.html` and `.json` (no screenshot, since a screenshot can't be scrubbed). `data/` is git-ignored.
- `POST /api/dev/captures` with `CaptureRequest(JobSource Site, CaptureKind Kind, string Url)`, mapped in Development only. The URL must be https on that site's own domain, and a profile must exist; otherwise a 400 with `errors.url` or `errors.profile`. Success queues `CaptureJobs.CaptureAsync` on the browser queue and returns 202.

**Interfaces:**
- Consumes: `IBrowserSession.PageAsync` (Task 4), `IDelay` (Task 6), `JobSites.IsOnSite` (Task 5), `BrowserQueue` (Task 8), `UserProfile`/`ContactInfo` (M1), `RecordingJobClient`/`ApiFactory` (Task 9).
- Produces:
  - `CaptureScrubber.Placeholder = "[removed]"`, `CaptureScrubber.TermsFrom(ContactInfo contact, IEnumerable<string> extraTerms) : IReadOnlyList<PersonalTerm>`, `CaptureScrubber.Scrub(string html, IReadOnlyList<PersonalTerm> terms) : ScrubResult`
  - `CaptureStore(IOptions<StorageOptions>, TimeProvider)` with `RawDirectory`, `ScrubbedDirectory`, `Task<CaptureFiles> SaveAsync(JobSource site, CaptureKind kind, Uri url, string html, byte[] screenshot, IReadOnlyList<PersonalTerm> terms, CancellationToken cancellationToken)`; `CaptureFiles(string RawHtml, string ScrubbedHtml)`; throws `CaptureScrubException` (with `Leftovers`) after saving the raw copy when personal data survives
  - `CaptureJobs(IBrowserSession, CaptureStore, LeaveNowDbContext, IDelay, IOptions<CaptureOptions>, ILogger<CaptureJobs>)` with `Task CaptureAsync(JobSource site, CaptureKind kind, string url, CancellationToken cancellationToken)` (browser queue)
  - `CaptureOptions { const string Section = "Capture"; List<string> ExtraTerms; TimeSpan SettleTime = 5 s }`
  - `CaptureEndpoints.CaptureRequest`, `MapCaptureEndpoints`

- [ ] **Step 1: Write the failing tests**

`tests/LeaveNow.Infrastructure.Tests/Capture/CaptureScrubberTests.cs`:

```csharp
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;

namespace LeaveNow.Infrastructure.Tests.Capture;

public class CaptureScrubberTests
{
    private static readonly ContactInfo Aisha = new()
    {
        FullName = "Aisha Rahman",
        Email = "aisha.rahman@example.com",
        Phone = "+60 12-345 6789",
        LinkedInUrl = "https://www.linkedin.com/in/aisha-rahman-123",
    };

    [Fact]
    public void Removes_name_email_and_phone_in_common_formats()
    {
        const string html = """
            <header>Aisha Rahman</header><p>Hi Aisha!</p>
            <a href="mailto:aisha.rahman@example.com">mail</a>
            <span>+60 12-345 6789</span><span>012 345 6789</span>
            <h1>Backend Developer</h1>
            """;

        var result = CaptureScrubber.Scrub(html, CaptureScrubber.TermsFrom(Aisha, []));

        Assert.Empty(result.Leftovers);
        Assert.DoesNotContain("Aisha", result.Html);
        Assert.DoesNotContain("Rahman", result.Html);
        Assert.DoesNotContain("aisha.rahman", result.Html);
        Assert.DoesNotContain("345 6789", result.Html);
        Assert.Contains("Backend Developer", result.Html);
        Assert.Contains(CaptureScrubber.Placeholder, result.Html);
    }

    [Fact]
    public void Keeps_structured_job_data_but_drops_executable_scripts()
    {
        const string html = """
            <script>window.__user = {"name":"someone"}</script>
            <script type="application/ld+json">{"@type":"JobPosting","title":"Backend Developer"}</script>
            <h1>Backend Developer</h1>
            """;

        var result = CaptureScrubber.Scrub(html, []);

        Assert.DoesNotContain("window.__user", result.Html);
        Assert.Contains("\"@type\":\"JobPosting\"", result.Html);
    }

    [Fact]
    public void Removes_linkedin_member_ids_profile_links_and_form_tokens()
    {
        const string html = """
            <code>{"entityUrn":"urn:li:fsd_profile:ACoAAB12345xyz"}</code>
            <a href="https://www.linkedin.com/in/someone-else-9/">recruiter</a>
            <input type="hidden" name="csrfToken" value="ajax:123456">
            <meta name="csrf-token" content="tok3n-value">
            """;

        var result = CaptureScrubber.Scrub(html, []);

        Assert.Contains("urn:li:fsd_profile:[removed]", result.Html);
        Assert.DoesNotContain("ACoAAB12345xyz", result.Html);
        Assert.DoesNotContain("someone-else-9", result.Html);
        Assert.DoesNotContain("ajax:123456", result.Html);
        Assert.DoesNotContain("tok3n-value", result.Html);
    }

    [Fact]
    public void Name_parts_match_whole_words_and_skip_connectors()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Ahmad bin Ali" }, []);

        var result = CaptureScrubber.Scrub("<p>Ahmad applied. Cabin crew at Alibaba. Ali says hi.</p>", terms);

        Assert.Equal("<p>[removed] applied. Cabin crew at Alibaba. [removed] says hi.</p>", result.Html);
    }

    [Fact]
    public void Reports_personal_data_it_could_not_remove()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Li Na" }, []);

        var result = CaptureScrubber.Scrub("""<code>{"name":"Li\u0020Na"}</code>""", terms);

        Assert.Equal(["full name"], result.Leftovers);
    }
}
```

`tests/LeaveNow.Infrastructure.Tests/Capture/CaptureStoreTests.cs`:

```csharp
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Tests;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Capture;

public sealed class CaptureStoreTests : IDisposable
{
    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("leavenow-capture-tests-").FullName;
    private readonly CaptureStore _store;

    public CaptureStoreTests() => _store = new CaptureStore(
        MsOptions.Create(new StorageOptions { DataDirectory = _dataDirectory }),
        new TestClock(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero)));

    public void Dispose() => Directory.Delete(_dataDirectory, recursive: true);

    [Fact]
    public async Task Saves_the_raw_page_and_a_scrubbed_copy_without_the_screenshot()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Aisha Rahman" }, []);

        var files = await _store.SaveAsync(
            JobSource.LinkedIn, CaptureKind.SearchResults, new Uri("https://www.linkedin.com/jobs/search/?keywords=dev"),
            "<header>Aisha Rahman</header><h1>Backend Developer</h1>", [1, 2, 3], terms, CancellationToken.None);

        Assert.Equal(Path.Combine(_store.RawDirectory, "linkedin-search-results-20261201-093000.html"), files.RawHtml);
        Assert.Contains("Aisha Rahman", await File.ReadAllTextAsync(files.RawHtml));
        Assert.True(File.Exists(Path.ChangeExtension(files.RawHtml, ".png")));
        var scrubbed = await File.ReadAllTextAsync(files.ScrubbedHtml);
        Assert.DoesNotContain("Aisha", scrubbed);
        Assert.Contains("Backend Developer", scrubbed);
        Assert.Contains("keywords=dev", await File.ReadAllTextAsync(Path.ChangeExtension(files.ScrubbedHtml, ".json")));
        Assert.Equal(
            ["linkedin-search-results-20261201-093000.html", "linkedin-search-results-20261201-093000.json"],
            Directory.GetFiles(_store.ScrubbedDirectory).Select(file => Path.GetFileName(file)).Order());
    }

    [Fact]
    public async Task Keeps_only_the_raw_copy_when_personal_data_survives_scrubbing()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Li Na" }, []);

        var error = await Assert.ThrowsAsync<CaptureScrubException>(() => _store.SaveAsync(
            JobSource.JobStreet, CaptureKind.JobDetails, new Uri("https://my.jobstreet.com/job/1"),
            """<code>{"name":"Li\u0020Na"}</code>""", [1], terms, CancellationToken.None));

        Assert.Equal(["full name"], error.Leftovers);
        Assert.Single(Directory.GetFiles(_store.RawDirectory, "*.html"));
        Assert.False(Directory.Exists(_store.ScrubbedDirectory));
    }
}
```

`tests/LeaveNow.Api.Tests/CaptureEndpointsTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;
using Microsoft.AspNetCore.Mvc;

namespace LeaveNow.Api.Tests;

public sealed class CaptureEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public CaptureEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private Task SaveProfileAsync() =>
        _client.PutAsJsonAsync("/api/profile", new ProfileData { Contact = new ContactInfo { FullName = "Aisha Rahman" } }, TestJson.Options);

    private Task<HttpResponseMessage> CaptureAsync(string url) =>
        _client.PostAsJsonAsync("/api/dev/captures", new CaptureEndpoints.CaptureRequest(JobSource.LinkedIn, CaptureKind.SearchResults, url), TestJson.Options);

    [Fact]
    public async Task Queues_a_capture_of_a_page_on_the_site()
    {
        await SaveProfileAsync();

        var response = await CaptureAsync("https://www.linkedin.com/jobs/search/?keywords=dev");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = Assert.Single(_factory.Jobs.Created);
        Assert.Equal(typeof(CaptureJobs), job.Type);
        Assert.Equal(nameof(CaptureJobs.CaptureAsync), job.Method.Name);
        Assert.Equal("https://www.linkedin.com/jobs/search/?keywords=dev", job.Args[2]);
    }

    [Fact]
    public async Task Refuses_a_page_on_another_website()
    {
        await SaveProfileAsync();

        var response = await CaptureAsync("https://example.com/jobs");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("url", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options))!.Errors.Keys);
        Assert.Empty(_factory.Jobs.Created);
    }

    [Fact]
    public async Task Needs_a_profile_to_scrub_with()
    {
        var response = await CaptureAsync("https://www.linkedin.com/jobs/search/?keywords=dev");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("profile", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestJson.Options))!.Errors.Keys);
    }
}
```

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests --filter "FullyQualifiedName~Capture"`
Expected: build FAILS with "The type or namespace name 'Capture' does not exist in the namespace 'LeaveNow.Infrastructure'".

- [ ] **Step 3: Write the implementation**

`src/LeaveNow.Infrastructure/Capture/CaptureKind.cs`:

```csharp
namespace LeaveNow.Infrastructure.Capture;

public enum CaptureKind
{
    SearchResults,
    JobDetails,
    Other,
}
```

`src/LeaveNow.Infrastructure/Capture/CaptureScrubber.cs`:

```csharp
using System.Net;
using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Infrastructure.Capture;

/// <summary>One piece of the user's personal data and how to find it. <see cref="Label"/> names it without repeating it.</summary>
public sealed record PersonalTerm(string Label, Regex Pattern);

public sealed record ScrubResult(string Html, IReadOnlyList<string> Leftovers);

/// <summary>
/// Removes personal data from a captured page before it can become a test fixture: executable scripts (they carry
/// the logged-in user's state), hidden form tokens, LinkedIn member IDs and profile links, every email address, and
/// the name, email and phone from the profile. It then decodes HTML, URL and JSON escapes and searches again, and
/// reports anything that survived, so an encoded copy of the user's name can't slip through.
/// </summary>
public static partial class CaptureScrubber
{
    public const string Placeholder = "[removed]";

    private const RegexOptions Matching = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly HashSet<string> NameConnectors = new(StringComparer.OrdinalIgnoreCase) { "bin", "binti", "binte", "bte" };

    public static IReadOnlyList<PersonalTerm> TermsFrom(ContactInfo contact, IEnumerable<string> extraTerms)
    {
        var terms = new List<PersonalTerm>();
        AddPhrase(terms, "full name", contact.FullName);

        var nameParts = NameWord().Matches(contact.FullName)
            .Select(match => match.Value)
            .Where(word => word.Length >= 3 && !NameConnectors.Contains(word))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        for (var i = 0; i < nameParts.Count; i++)
        {
            terms.Add(new PersonalTerm($"name part {i + 1}", WholeWord(nameParts[i])));
        }

        var email = contact.Email.Trim();
        if (email.Contains('@'))
        {
            terms.Add(new PersonalTerm("email", new Regex(Regex.Escape(email), Matching)));
            var localPart = email.Split('@')[0];
            if (localPart.Length >= 3)
            {
                terms.Add(new PersonalTerm("email name", WholeWord(localPart)));
            }
        }

        var digits = new string(contact.Phone.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length >= 7)
        {
            foreach (var variant in PhoneVariants(digits))
            {
                terms.Add(new PersonalTerm("phone", Digits(variant)));
            }
        }

        if (LinkedInSlug().Match(contact.LinkedInUrl) is { Success: true } slug)
        {
            terms.Add(new PersonalTerm("LinkedIn profile", new Regex(Regex.Escape(slug.Groups[1].Value), Matching)));
        }

        foreach (var extra in extraTerms)
        {
            AddPhrase(terms, "extra term", extra);
        }

        return terms;
    }

    public static ScrubResult Scrub(string html, IReadOnlyList<PersonalTerm> terms)
    {
        var text = ExecutableScript().Replace(html, "");
        text = HiddenInput().Replace(text, "");
        text = TokenMeta().Replace(text, "");
        text = LinkedInMemberUrn().Replace(text, $"urn:li:$1:{Placeholder}");
        text = LinkedInProfileLink().Replace(text, $"linkedin.com/in/{Placeholder}");
        text = EmailAddress().Replace(text, Placeholder);
        foreach (var term in terms)
        {
            text = term.Pattern.Replace(text, Placeholder);
        }

        var decoded = Decode(text);
        var leftovers = terms.Where(term => term.Pattern.IsMatch(decoded)).Select(term => term.Label).Distinct().ToList();
        return new ScrubResult(text, leftovers);
    }

    private static void AddPhrase(List<PersonalTerm> terms, string label, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0)
        {
            terms.Add(new PersonalTerm(label, new Regex($@"(?<!\w){string.Join(@"[\s\u00A0]+", words.Select(Regex.Escape))}(?!\w)", Matching)));
        }
    }

    private static Regex WholeWord(string word) => new($@"(?<!\w){Regex.Escape(word)}(?!\w)", Matching);

    private static Regex Digits(string digits) =>
        new($@"(?<!\d){string.Join(@"[\s\-().]*", digits.Select(digit => digit.ToString()))}(?!\d)", Matching);

    // Malaysian numbers appear both with the country code (+60 12-345 6789) and without it (012-345 6789).
    private static IEnumerable<string> PhoneVariants(string digits)
    {
        yield return digits;
        if (digits.StartsWith("60", StringComparison.Ordinal))
        {
            yield return "0" + digits[2..];
        }
        else if (digits.StartsWith('0'))
        {
            yield return "60" + digits[1..];
        }
    }

    private static string Decode(string text)
    {
        var unescaped = JsonUnicodeEscape().Replace(text, match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());
        return WebUtility.UrlDecode(WebUtility.HtmlDecode(unescaped));
    }

    [GeneratedRegex(@"<script\b(?![^>]*\btype\s*=\s*[""']?application/(?:ld\+)?json)[^>]*>.*?</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ExecutableScript();

    [GeneratedRegex(@"<input\b[^>]*\btype\s*=\s*[""']?hidden\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenInput();

    [GeneratedRegex(@"<meta\b[^>]*(?:csrf|token)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex TokenMeta();

    [GeneratedRegex(@"urn:li:(fsd_profile|fs_miniProfile|fs_profile|member):[A-Za-z0-9_-]+")]
    private static partial Regex LinkedInMemberUrn();

    [GeneratedRegex(@"linkedin\.com/in/[^/""'?#\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInProfileLink();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailAddress();

    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})")]
    private static partial Regex JsonUnicodeEscape();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex NameWord();

    [GeneratedRegex(@"linkedin\.com/in/([^/?#\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInSlug();
}
```

`src/LeaveNow.Infrastructure/Capture/CaptureStore.cs`:

```csharp
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Capture;

public sealed record CaptureFiles(string RawHtml, string ScrubbedHtml);

public sealed class CaptureScrubException(IReadOnlyList<string> leftovers)
    : Exception($"Personal data survived scrubbing ({string.Join(", ", leftovers)}). Only the raw copy was saved; don't copy anything from this capture into tests.")
{
    public IReadOnlyList<string> Leftovers { get; } = leftovers;
}

/// <summary>
/// Saves real pages for writing and testing the site adapters (milestone 2b). The raw copy, with its screenshot, stays
/// in the git-ignored data folder; only the scrubbed copy may be copied into tests/.
/// </summary>
public sealed partial class CaptureStore(IOptions<StorageOptions> storage, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string RawDirectory => Path.Combine(storage.Value.DataDirectory, "captures", "raw");
    public string ScrubbedDirectory => Path.Combine(storage.Value.DataDirectory, "captures", "scrubbed");

    public async Task<CaptureFiles> SaveAsync(
        JobSource site,
        CaptureKind kind,
        Uri url,
        string html,
        byte[] screenshot,
        IReadOnlyList<PersonalTerm> terms,
        CancellationToken cancellationToken)
    {
        var capturedAt = clock.GetUtcNow();
        var name = $"{site.ToString().ToLowerInvariant()}-{KebabCase(kind.ToString())}-{capturedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";

        Directory.CreateDirectory(RawDirectory);
        var raw = Path.Combine(RawDirectory, name);
        await File.WriteAllTextAsync(raw + ".html", html, cancellationToken);
        await File.WriteAllBytesAsync(raw + ".png", screenshot, cancellationToken);
        await File.WriteAllTextAsync(raw + ".json", JsonSerializer.Serialize(new CaptureInfo(site, kind, url.ToString(), capturedAt), Json), cancellationToken);

        var page = CaptureScrubber.Scrub(html, terms);
        var address = CaptureScrubber.Scrub(url.ToString(), terms);
        var leftovers = page.Leftovers.Union(address.Leftovers).ToList();
        if (leftovers.Count > 0)
        {
            throw new CaptureScrubException(leftovers);
        }

        Directory.CreateDirectory(ScrubbedDirectory);
        var scrubbed = Path.Combine(ScrubbedDirectory, name);
        await File.WriteAllTextAsync(scrubbed + ".html", page.Html, cancellationToken);
        await File.WriteAllTextAsync(scrubbed + ".json", JsonSerializer.Serialize(new CaptureInfo(site, kind, address.Html, capturedAt), Json), cancellationToken);
        return new CaptureFiles(raw + ".html", scrubbed + ".html");
    }

    private sealed record CaptureInfo(JobSource Site, CaptureKind Kind, string Url, DateTimeOffset CapturedAt);

    private static string KebabCase(string value) => WordStart().Replace(value, "-$1").ToLowerInvariant();

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex WordStart();
}
```

`src/LeaveNow.Infrastructure/Options/CaptureOptions.cs`:

```csharp
namespace LeaveNow.Infrastructure.Options;

public class CaptureOptions
{
    public const string Section = "Capture";

    /// <summary>More text to scrub from captured pages, such as the name a site shows if it differs from your resume.</summary>
    public List<string> ExtraTerms { get; set; } = [];
    /// <summary>How long a page gets to fill in after it loads, before it is saved.</summary>
    public TimeSpan SettleTime { get; set; } = TimeSpan.FromSeconds(5);
}
```

`src/LeaveNow.Infrastructure/Capture/CaptureJobs.cs`:

```csharp
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Capture;

public sealed class CaptureJobs(
    IBrowserSession browser,
    CaptureStore store,
    LeaveNowDbContext db,
    IDelay delay,
    IOptions<CaptureOptions> options,
    ILogger<CaptureJobs> logger)
{
    /// <summary>Opens <paramref name="url"/> in LeaveNow's logged-in Chrome and saves it raw and scrubbed (see <see cref="CaptureStore"/>).</summary>
    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task CaptureAsync(JobSource site, CaptureKind kind, string url, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Save your profile first: the scrubber removes your name, email and phone using it.");

        var page = await browser.PageAsync();
        await page.GotoAsync(url);
        await delay.WaitAsync(options.Value.SettleTime, cancellationToken);
        var html = await page.ContentAsync();
        var screenshot = await page.ScreenshotAsync(new() { FullPage = true });

        var terms = CaptureScrubber.TermsFrom(profile.Data.Contact, options.Value.ExtraTerms);
        var files = await store.SaveAsync(site, kind, new Uri(url), html, screenshot, terms, cancellationToken);
        logger.LogInformation("Captured {Site} {Kind}: raw {Raw}, scrubbed {Scrubbed}", site, kind, files.RawHtml, files.ScrubbedHtml);
    }
}
```

In `src/LeaveNow.Infrastructure/DependencyInjection.cs`, add `using LeaveNow.Infrastructure.Capture;` at the top, add after the `services.Configure<DiscoveryOptions>(...)` line:

```csharp
        services.Configure<CaptureOptions>(configuration.GetSection(CaptureOptions.Section));
```

and add after `services.AddScoped<BrowserJobs>();`:

```csharp
        services.AddSingleton<CaptureStore>();
        services.AddScoped<CaptureJobs>();
```

`src/LeaveNow.Api/Endpoints/CaptureEndpoints.cs`:

```csharp
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Capture;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

/// <summary>Development only: saves real site pages for writing the site adapters (README "Capturing pages for the site adapters").</summary>
public static class CaptureEndpoints
{
    public sealed record CaptureRequest(JobSource Site, CaptureKind Kind, string Url);

    public static RouteGroupBuilder MapCaptureEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/dev/captures", Capture);
        return api;
    }

    private static async Task<IResult> Capture(CaptureRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var url) || !JobSites.IsOnSite(request.Site, url))
        {
            errors.Add("url", $"Use an https link on the {request.Site} website.");
        }

        if (!await db.Profiles.AnyAsync(cancellationToken))
        {
            errors.Add("profile", "Save your profile first: capturing removes your name, email and phone using it.");
        }

        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var address = url!.ToString();
        jobs.Enqueue<CaptureJobs>(capture => capture.CaptureAsync(request.Site, request.Kind, address, CancellationToken.None));
        return Results.Accepted();
    }
}
```

In `src/LeaveNow.Api/Program.cs`, add after `api.MapSiteEndpoints();`:

```csharp
if (app.Environment.IsDevelopment())
{
    api.MapCaptureEndpoints();
}
```

In `README.md`, add this section after "## API conventions":

````markdown
## Capturing pages for the site adapters

Milestone 2b writes the LinkedIn and JobStreet readers from real pages. With the API running in Development (the `http` launch profile):

1. On **Settings → Job sites**, click **Open login window** for the site, log in by hand, then close the window.
2. Make sure your profile has your full name, email and phone. The scrubber removes them from captured pages. If a site shows your name differently from your resume, add that spelling too: `dotnet user-secrets set "Capture:ExtraTerms:0" "<name as the site shows it>" --project src/LeaveNow.Api`.
3. Copy the page's address from your browser and run (in PowerShell):

   ```powershell
   $headers = @{ 'X-LeaveNow' = '1' }
   $body = @{ site = 'LinkedIn'; kind = 'SearchResults'; url = '<page address>' } | ConvertTo-Json
   Invoke-RestMethod -Method Post http://localhost:5272/api/dev/captures -Headers $headers -ContentType 'application/json' -Body $body
   ```

   `site` is `LinkedIn` or `JobStreet`; `kind` is `SearchResults`, `JobDetails` or `Other`. LeaveNow's Chrome window opens the page, waits 5 seconds, saves it and closes. Check the job under **Succeeded** in the Hangfire dashboard.
4. Files land in `src/LeaveNow.Api/data/captures/` (git-ignored):
   - `raw/<site>-<kind>-<UTC time>.html`, `.png`, `.json`: exactly what the browser showed. Never commit these.
   - `scrubbed/<site>-<kind>-<UTC time>.html`, `.json`: scripts, form tokens, LinkedIn member IDs, email addresses, and your name, email and phone removed. Only these may be copied into `tests/`.
5. Before copying a scrubbed file anywhere, open it in a text editor and search for your name, email and phone.
6. If the Hangfire job fails with "Personal data survived scrubbing", the page holds your details in an encoded form. Only the raw copy exists; capture a different page instead.
````

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test tests/LeaveNow.Infrastructure.Tests`
Expected: `Passed!  - Failed: 0, Passed: 63` (56 + 5 scrubber + 2 store tests; `BrowserQueueTests` now also checks `CaptureJobs`).

Run: `dotnet test tests/LeaveNow.Api.Tests`
Expected: `Passed!  - Failed: 0, Passed: 33` (30 + 3 capture endpoint tests).

- [ ] **Step 5: Commit**

```bash
git add src/LeaveNow.Infrastructure src/LeaveNow.Api tests/LeaveNow.Infrastructure.Tests tests/LeaveNow.Api.Tests README.md
git commit -m "Add a development tool to capture and scrub real site pages"
```

---

### Task 11: Jobs page

**Files:**
- Modify: `web/src/lib/api.ts` (accept empty 202 bodies)
- Modify: `web/src/lib/types.ts`
- Modify: `web/src/lib/endpoints.ts` (replace)
- Create: `web/src/lib/format.ts`
- Modify: `web/src/pages/JobsPage.tsx` (replace)
- Create: `.claude/skills/verify-leavenow/fixtures/sites.json`
- Modify: `.claude/skills/verify-leavenow/scripts/launch.ps1`
- Modify: `.claude/skills/verify-leavenow/scripts/drive.cs` (add the `jobs` journey)
- Modify: `.claude/skills/verify-leavenow/SKILL.md`
- Create: `.claude/skills/verify-leavenow/features/jobs.md`
- Modify: `.claude/skills/verify-leavenow/features/README.md` (replace)
- Modify: `.claude/skills/verify-leavenow/features/background-jobs.md`

**Data shape:** TypeScript mirrors of the API records: `JobSource = 'LinkedIn' | 'JobStreet'`, `JobStatus` (every backend status name), `JobListItem`, `DiscoveryStatus`, `SitePauseReason`, `SiteState`. The page holds one piece of local state, the status filter (`JobStatus | ''`, where `''` means all), which is part of the jobs query key. A scan counts as running while `lastStartedAt` is later than `lastFinishedAt`. The verification fixture is the `SiteFixture` JSON from Task 5: LinkedIn returns three jobs (Acme passes, Globex hits the skipped company, Initech's salary is below 8,000), JobStreet answers every search with a CAPTCHA.

**Interfaces:**
- Consumes: `GET /api/jobs`, `GET /api/discovery`, `POST /api/discovery/scan` (Task 9); `FixtureJobSite.LoadFile` and `Discovery:FixtureFile` (Task 5); `Discovery:AutoScan` and `Discovery:Policy` (Tasks 5 and 8).
- Produces:
  - `getJobs(status: JobStatus | '')`, `getDiscovery()`, `scanNow()`, `getSites()`, `resumeSite(site: JobSource)`, `openLoginWindow(site: JobSource)` in `web/src/lib/endpoints.ts` (the site functions are used in Task 12)
  - `formatDateTime(iso: string): string` in `web/src/lib/format.ts`
  - drive.cs journey `jobs` and helpers `SetUpAndScan()`, `ScanNow()` (used again in Task 12)

- [ ] **Step 1: Write the failing journey**

`.claude/skills/verify-leavenow/fixtures/sites.json`:

```json
{
  "LinkedIn": {
    "pages": [
      [
        {
          "externalId": "fixture-li-1",
          "title": "Backend Developer",
          "company": "Acme Sdn Bhd",
          "location": "Kuala Lumpur",
          "url": "https://example.com/fixture/linkedin/1",
          "salaryText": "RM 9,000 - 11,000 per month",
          "postedAt": null
        },
        {
          "externalId": "fixture-li-2",
          "title": "Senior .NET Engineer",
          "company": "Globex Berhad",
          "location": "Petaling Jaya",
          "url": "https://example.com/fixture/linkedin/2",
          "salaryText": null,
          "postedAt": null
        },
        {
          "externalId": "fixture-li-3",
          "title": "Junior Backend Developer",
          "company": "Initech",
          "location": "Penang",
          "url": "https://example.com/fixture/linkedin/3",
          "salaryText": "RM 3,000 - 4,000 per month",
          "postedAt": null
        }
      ]
    ],
    "details": {
      "https://example.com/fixture/linkedin/1": {
        "description": "Build and run REST APIs in C# and .NET. At least 3 years of experience.",
        "applyType": "InSite"
      }
    }
  },
  "JobStreet": {
    "searchProblem": "Captcha"
  }
}
```

In `.claude/skills/verify-leavenow/scripts/launch.ps1`, after the line `$env:LEAVENOW_API_URL = "http://localhost:$ApiPort"`, add:

```powershell
# Discovery reads the fixture sites instead of LinkedIn and JobStreet, scans only when a journey clicks Scan now,
# and barely pauses between page loads.
$env:Discovery__FixtureFile = (Resolve-Path (Join-Path $PSScriptRoot '..\fixtures\sites.json')).Path
$env:Discovery__AutoScan = 'false'
$env:Discovery__Policy__MinPageDelay = '00:00:00'
$env:Discovery__Policy__MaxPageDelay = '00:00:01'
```

In `.claude/skills/verify-leavenow/scripts/drive.cs`:
- replace `// Journeys: shell, hangfire. Exit code 0 = PASS.` with `// Journeys: shell, hangfire, jobs. Exit code 0 = PASS.` (keep the rest of that line);
- replace `var journeys = new[] { "shell", "hangfire" };` with `var journeys = new[] { "shell", "hangfire", "jobs" };`;
- after `case "hangfire": await Hangfire(); break;` add `case "jobs": await Jobs(); break;`;
- add these functions just before `async Task Shot(string name)`:

```csharp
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
    await Assertions.Expect(rows).ToHaveCountAsync(4, new() { Timeout = 90_000 });
    await Assertions.Expect(page.GetByText("Last scan finished")).ToBeVisibleAsync(new() { Timeout = 90_000 });
    await Assertions.Expect(rows.Filter(new() { HasText = "Acme Sdn Bhd" })).ToContainTextAsync("Screened");
    await Assertions.Expect(rows.Filter(new() { HasText = "Globex Berhad" })).ToContainTextAsync("Excluded company: Globex");
    await Assertions.Expect(rows.Filter(new() { HasText = "Initech" })).ToContainTextAsync("Salary below MYR 8,000/month");
    Note($"Scan finished; header + 3 fixture jobs, screened as expected:\n{await page.GetByRole(AriaRole.Table).InnerTextAsync()}");
    await Shot("jobs");

    await page.GetByLabel("Status").SelectOptionAsync("Rejected");
    await Assertions.Expect(rows).ToHaveCountAsync(3);
    await Assertions.Expect(rows.Filter(new() { HasText = "Acme Sdn Bhd" })).ToHaveCountAsync(0);
    Note("Status filter 'Rejected' shows only the two rejected jobs.");
    await Shot("rejected");
}
```

- [ ] **Step 2: Run the journey to verify it fails**

Run (PowerShell, repo root):

```powershell
docker compose up -d
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Expected: launch prints `READY runId=…`; the journey ends with `RESULT FAIL` and a timeout waiting for the **Scan now** button (the Jobs page is still the placeholder). Cleanup runs either way.

- [ ] **Step 3: Write the web code**

In `web/src/lib/api.ts`, replace the first branch of `handle`:

```ts
  if (response.ok) {
    return (response.status === 204 ? undefined : await response.json()) as T
  }
```

with:

```ts
  if (response.ok) {
    // 202 Accepted and 204 No Content come back without a body.
    const text = await response.text()
    return (text ? JSON.parse(text) : undefined) as T
  }
```

Append to `web/src/lib/types.ts`:

```ts
export type JobSource = 'LinkedIn' | 'JobStreet'

export type JobStatus =
  | 'Discovered'
  | 'Rejected'
  | 'Screened'
  | 'BelowThreshold'
  | 'Scored'
  | 'Notified'
  | 'Declined'
  | 'Approved'
  | 'Tailored'
  | 'Applying'
  | 'Applied'
  | 'Failed'
  | 'NeedsManual'

export type JobListItem = {
  id: number
  source: JobSource
  title: string
  company: string
  location: string | null
  salaryText: string | null
  postedAt: string | null
  discoveredAt: string
  status: JobStatus
  rejectReason: string | null
  url: string
}

export type DiscoveryStatus = {
  autoScan: boolean
  nextScanAt: string | null
  lastStartedAt: string | null
  lastFinishedAt: string | null
}

export type SitePauseReason = 'Captcha' | 'LoggedOut' | 'RepeatedFailures'

export type SiteState = {
  site: JobSource
  displayName: string
  isPaused: boolean
  pauseReason: SitePauseReason | null
  pausedUntil: string | null
  consecutiveFailures: number
  lastError: string | null
  lastScanAt: string | null
  dryRunOnly: boolean
}
```

Replace `web/src/lib/endpoints.ts` with:

```ts
import { api, ApiError } from './api'
import type {
  AnswerBankEntry,
  AnswerInput,
  DiscoveryStatus,
  Health,
  JobListItem,
  JobPreferences,
  JobSource,
  JobStatus,
  ProfileData,
  ProfileResponse,
  SavedSearch,
  SavedSearchInput,
  SiteState,
} from './types'

export const getHealth = () => api.get<Health>('/api/health')

export async function getProfile(): Promise<ProfileResponse | null> {
  try {
    return await api.get<ProfileResponse>('/api/profile')
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) return null
    throw error
  }
}
export const saveProfile = (data: ProfileData) => api.send<ProfileResponse>('PUT', '/api/profile', data)
export const uploadResume = (file: File) => api.upload<ProfileResponse>('/api/profile/resume', file)

export const getPreferences = () => api.get<JobPreferences>('/api/preferences')
export const savePreferences = (preferences: JobPreferences) =>
  api.send<JobPreferences>('PUT', '/api/preferences', preferences)

export const getSearches = () => api.get<SavedSearch[]>('/api/searches')
export const createSearch = (input: SavedSearchInput) => api.send<SavedSearch>('POST', '/api/searches', input)
export const updateSearch = (id: number, input: SavedSearchInput) =>
  api.send<SavedSearch>('PUT', `/api/searches/${id}`, input)
export const deleteSearch = (id: number) => api.send<void>('DELETE', `/api/searches/${id}`)

export const getAnswers = () => api.get<AnswerBankEntry[]>('/api/answers')
export const createAnswer = (input: AnswerInput) => api.send<AnswerBankEntry>('POST', '/api/answers', input)
export const updateAnswer = (id: number, input: AnswerInput) =>
  api.send<AnswerBankEntry>('PUT', `/api/answers/${id}`, input)
export const deleteAnswer = (id: number) => api.send<void>('DELETE', `/api/answers/${id}`)

export const getJobs = (status: JobStatus | '') =>
  api.get<JobListItem[]>(status ? `/api/jobs?status=${status}` : '/api/jobs')

export const getDiscovery = () => api.get<DiscoveryStatus>('/api/discovery')
export const scanNow = () => api.send<void>('POST', '/api/discovery/scan')

export const getSites = () => api.get<SiteState[]>('/api/sites')
export const resumeSite = (site: JobSource) => api.send<SiteState>('POST', `/api/sites/${site}/resume`)
export const openLoginWindow = (site: JobSource) => api.send<void>('POST', `/api/sites/${site}/login`)
```

`web/src/lib/format.ts`:

```ts
export const formatDateTime = (iso: string) => new Date(iso).toLocaleString()
```

Replace `web/src/pages/JobsPage.tsx` with:

```tsx
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { ErrorText } from '@/components/form'
import { card, primaryButton } from '@/components/styles'
import { getDiscovery, getJobs, scanNow } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type { DiscoveryStatus, JobListItem, JobStatus } from '@/lib/types'

// Scans run in the background on the API; polling shows new jobs as they arrive.
const refetchInterval = 10_000

const statusFilters: { value: JobStatus | ''; label: string }[] = [
  { value: '', label: 'All' },
  { value: 'Screened', label: 'Screened' },
  { value: 'Rejected', label: 'Rejected' },
  { value: 'Discovered', label: 'Discovered' },
]

const statusStyle: Partial<Record<JobStatus, string>> = {
  Screened: 'bg-green-100 text-green-800',
  Rejected: 'bg-slate-200 text-slate-700',
  Discovered: 'bg-amber-100 text-amber-800',
}

const cell = 'px-3 py-2'

export default function JobsPage() {
  const [status, setStatus] = useState<JobStatus | ''>('')
  const jobs = useQuery({ queryKey: ['jobs', status], queryFn: () => getJobs(status), refetchInterval })

  return (
    <div className="space-y-4">
      <ScanPanel />
      <div className="flex items-center gap-3">
        <h1 className="text-lg font-semibold">Jobs</h1>
        <label className="ml-auto flex items-center gap-2 text-sm text-slate-700">
          Status
          <select
            value={status}
            onChange={(e) => setStatus(e.target.value as JobStatus | '')}
            className="rounded-md border border-slate-300 bg-white px-2 py-1.5 text-sm"
          >
            {statusFilters.map((filter) => (
              <option key={filter.label} value={filter.value}>
                {filter.label}
              </option>
            ))}
          </select>
        </label>
      </div>
      {jobs.isPending ? (
        <p>Loading…</p>
      ) : jobs.isError ? (
        <ErrorText error={jobs.error} />
      ) : jobs.data.length === 0 ? (
        <p className="text-sm text-slate-600">
          {status
            ? `No ${status.toLowerCase()} jobs.`
            : 'No jobs yet. Add a saved search and log in to the sites in Settings, then click Scan now.'}
        </p>
      ) : (
        <JobTable jobs={jobs.data} />
      )}
    </div>
  )
}

function ScanPanel() {
  const queryClient = useQueryClient()
  const discovery = useQuery({ queryKey: ['discovery'], queryFn: getDiscovery, refetchInterval })
  const scan = useMutation({
    mutationFn: scanNow,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['discovery'] }),
  })

  return (
    <section aria-label="Scanning" className={`${card} flex flex-wrap items-center gap-3 text-sm`}>
      {discovery.isPending ? (
        <span>Loading…</span>
      ) : discovery.isError ? (
        <ErrorText error={discovery.error} />
      ) : (
        <span className="text-slate-700">{scanSummary(discovery.data)}</span>
      )}
      <button
        type="button"
        className={`${primaryButton} ml-auto`}
        disabled={scan.isPending}
        onClick={() => scan.mutate()}
      >
        Scan now
      </button>
      {scan.isSuccess && (
        <span role="status" className="w-full text-green-700">
          Scan queued. New jobs appear below as they're found.
        </span>
      )}
      {scan.isError && <ErrorText error={scan.error} />}
    </section>
  )
}

function scanSummary({ autoScan, nextScanAt, lastStartedAt, lastFinishedAt }: DiscoveryStatus) {
  const running =
    lastStartedAt !== null && (lastFinishedAt === null || Date.parse(lastStartedAt) > Date.parse(lastFinishedAt))
  const last = running
    ? 'Scanning now…'
    : lastFinishedAt
      ? `Last scan finished ${formatDateTime(lastFinishedAt)}.`
      : 'No scan yet.'
  const next = !autoScan
    ? 'Automatic scans are off.'
    : nextScanAt
      ? `Next automatic scan after ${formatDateTime(nextScanAt)}.`
      : 'First automatic scan within 15 minutes.'
  return `${last} ${next}`
}

function JobTable({ jobs }: { jobs: JobListItem[] }) {
  return (
    <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white">
      <table className="w-full text-left text-sm">
        <thead className="bg-slate-100 text-slate-600">
          <tr>
            <th className={cell}>Job</th>
            <th className={cell}>Location</th>
            <th className={cell}>Salary</th>
            <th className={cell}>Site</th>
            <th className={cell}>Status</th>
            <th className={cell}>Found</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-slate-200">
          {jobs.map((job) => (
            <tr key={job.id} className="align-top">
              <td className={cell}>
                <a href={job.url} target="_blank" rel="noreferrer" className="font-medium hover:underline">
                  {job.title}
                </a>
                <div className="text-slate-600">{job.company}</div>
              </td>
              <td className={cell}>{job.location ?? ''}</td>
              <td className={cell}>{job.salaryText ?? <span className="text-slate-500">Not shown</span>}</td>
              <td className={cell}>{job.source}</td>
              <td className={cell}>
                <span className={`rounded px-1.5 py-0.5 text-xs ${statusStyle[job.status] ?? 'bg-slate-100 text-slate-700'}`}>
                  {job.status}
                </span>
                {job.rejectReason && <div className="mt-1 text-xs text-slate-600">{job.rejectReason}</div>}
              </td>
              <td className={cell}>{formatDateTime(job.discoveredAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
```

- [ ] **Step 4: Build and lint**

Run (in `web/`): `npm run build && npm run lint`
Expected: `vite build` prints `✓ built in …`, and oxlint exits with code 0 and lists no warnings or errors.

- [ ] **Step 5: Document the feature for the verify skill**

`.claude/skills/verify-leavenow/features/jobs.md`:

````markdown
# Jobs page and discovery

The home page (`/`) lists the jobs discovery has stored, newest first: title (opens the listing in a new tab), company, location, salary as the site shows it (or "Not shown"), site, status and, for a rejected job, the reason. A **Status** filter narrows it to Screened, Rejected or Discovered. The **Scanning** panel above it says whether a scan is running, when the last one finished and when the next automatic one is due; **Scan now** queues a scan. Sources: `web/src/pages/JobsPage.tsx`, `src/LeaveNow.Api/Endpoints/JobEndpoints.cs`, `src/LeaveNow.Api/Endpoints/DiscoveryEndpoints.cs`, `src/LeaveNow.Infrastructure/Discovery/`.

## Sub-features

- **Scan now:** `POST /api/discovery/scan` queues `DiscoveryJobs.ScanNowAsync` on the `browser` queue and returns 202. The panel shows "Scanning now…" while `lastStartedAt` is later than `lastFinishedAt`.
- **A scan:** for each site that isn't paused, finish jobs left in Discovered, then read 1-3 result pages per enabled saved search that includes the site, store at most 15 new listings per site, skip known IDs and reposts (same normalized title and company within 30 days), and pause 5-15 s before each page load after the first.
- **Screening (no AI):** skipped company, skipped word, top of the salary range below the minimum (only when a salary in the same currency is shown), more years required than the maximum. A job rejected on the results page is never opened.
- **List:** `GET /api/jobs?status=<status>`, newest first, at most 200; an unknown status is a 400 with `errors.status`. The page refetches every 10 s.

## How to get to it (user POV)

Open the app; Jobs is the home page. Preferences and saved searches are set on Settings.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
```

Steps: on Settings, fill **Companies to skip (comma-separated)** with `Globex` and **Minimum monthly salary** with `8000`, click **Save preferences** and expect `Saved`; type `Backend developer` in **Keywords** and click **Add search**; click the **Jobs** link, click **Scan now** and expect the status `Scan queued`; wait (up to 90 s) for 4 table rows (header plus 3 jobs) and for `Last scan finished`; expect the Acme row `Screened`, the Globex row `Excluded company: Globex` and the Initech row `Salary below MYR 8,000/month`; choose **Status → Rejected** and expect 3 rows and no Acme row.

End state that proves it: `RESULT PASS`, the jobs table copied into `journey.log`, and screenshots `settings`, `jobs` and `rejected`. Side effect check:

```powershell
docker compose exec -T postgres psql -U leavenow -d <database from run.json> -c 'SELECT "ExternalId", "Status", "RejectReason" FROM "Jobs" ORDER BY "Id"'
```

shows `fixture-li-1 | Screened`, `fixture-li-2 | Rejected | Excluded company: Globex` and `fixture-li-3 | Rejected | Salary below MYR 8,000/month: RM 3,000 - 4,000 per month`.

## Gotchas

- Verification runs never reach LinkedIn or JobStreet: `launch.ps1` points `Discovery:FixtureFile` at `fixtures/sites.json`, turns `Discovery:AutoScan` off and cuts the page delay to at most 1 s. The fixture LinkedIn has the three jobs above; the fixture JobStreet answers every search with a CAPTCHA, which the `sites` journey relies on.
- Run `jobs` once per launch. It saves preferences and adds a saved search every time, and it waits for the first `Last scan finished`, which only proves this scan finished on a fresh run.
- In the user's own app there are no real site readers until milestone 2b, so a scan there stores nothing.
````

Replace `.claude/skills/verify-leavenow/features/README.md` with:

```markdown
# LeaveNow feature map

One file per user-facing feature. Each says what it is, how a user reaches it, how to drive it, and what end state proves it works.

| Feature | Surface | Journey | File |
|---|---|---|---|
| App shell and navigation | Web | `shell` | [app-shell.md](app-shell.md) |
| API health | HTTP | (curl / `Invoke-RestMethod`) | [api-health.md](api-health.md) |
| Background jobs dashboard | Web (Hangfire) | `hangfire` | [background-jobs.md](background-jobs.md) |
| Jobs page and discovery | Web | `jobs` | [jobs.md](jobs.md) |

## Built without a journey yet

- **Profile** (`/profile`): resume upload, Claude-parsed editable profile (milestone 1).
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1). The `jobs` journey uses the preferences and saved-search forms but doesn't check them on their own.

## Not built yet

See `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10: the LinkedIn and JobStreet readers (milestone 2b), scores on the Jobs page (milestone 3), the Telegram bot, tailored resume PDFs and applying (milestones 4-6).
```

In `.claude/skills/verify-leavenow/features/background-jobs.md`, replace the line

```markdown
- Jobs, Retries, Recurring Jobs pages: empty until milestone 2 adds scanning.
```

with

```markdown
- Recurring Jobs: in the user's app, `discovery` (cron `*/15 * * * *`, calling `DiscoveryJobs.TickAsync`). Verification runs turn automatic scans off, so there it's absent.
- Jobs: scans (`DiscoveryJobs.ScanNowAsync`), login windows (`BrowserJobs.OpenLoginAsync`) and page captures (`CaptureJobs.CaptureAsync`) all appear on the `browser` queue. Browser jobs never retry on their own.
```

In `.claude/skills/verify-leavenow/SKILL.md`:
- at the end of the paragraph that starts `It checks Postgres with \`pg_isready\``, add: `It also points \`Discovery:FixtureFile\` at \`fixtures/sites.json\`, turns \`Discovery:AutoScan\` off and shortens the page delay to at most 1 s, so a scan only happens when a journey clicks **Scan now**, finishes in seconds, and never reaches LinkedIn or JobStreet.`
- after the table row that starts ``| `hangfire` |``, add:

```markdown
| `jobs` | [jobs](features/jobs.md) | Saving preferences and a search, then **Scan now**, lists the 3 fixture LinkedIn jobs: Acme Screened, Globex rejected as a skipped company, Initech rejected for low salary; the Rejected filter shows only those two |
```

- [ ] **Step 6: Run the journeys to verify they pass**

Run (PowerShell, repo root):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- shell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- hangfire
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Expected: each journey ends with `RESULT PASS`. Open the `jobs` evidence folder printed by drive.cs and check `jobs.png` shows the three rows with their statuses and reasons.

- [ ] **Step 7: Commit**

```bash
git add web/src .claude/skills/verify-leavenow
git commit -m "Show discovered jobs with screening results on the Jobs page"
```

---

### Task 12: Job sites in Settings

**Files:**
- Create: `web/src/pages/settings/SitesSection.tsx`
- Modify: `web/src/pages/SettingsPage.tsx`
- Modify: `.claude/skills/verify-leavenow/scripts/drive.cs` (add the `sites` journey)
- Modify: `.claude/skills/verify-leavenow/SKILL.md`
- Create: `.claude/skills/verify-leavenow/features/job-sites.md`
- Modify: `.claude/skills/verify-leavenow/features/README.md`

**Data shape:** One row per `SiteState` from `GET /api/sites`, labelled by the site's display name (`aria-label`), in a region named "Job sites". Status text is `Active`, or `Paused: <reason>, until <time>` / `Paused: <reason>, until you resume it`; reason texts come from a `Record<SitePauseReason, string>` table. Each row owns two mutations: open the login window (shows a confirmation) and resume (refetches the list).

**Interfaces:**
- Consumes: `getSites`, `resumeSite`, `openLoginWindow`, `formatDateTime`, `SiteState`, `SitePauseReason` (Task 11); `SetUpAndScan()`, `ScanNow()` journey helpers (Task 11); `GET /api/sites`, `POST /api/sites/{site}/resume`, `POST /api/sites/{site}/login` (Task 9).
- Produces: `SitesSection` component; drive.cs journey `sites`.

- [ ] **Step 1: Write the failing journey**

In `.claude/skills/verify-leavenow/scripts/drive.cs`:
- replace `// Journeys: shell, hangfire, jobs.` with `// Journeys: shell, hangfire, jobs, sites.`;
- replace `var journeys = new[] { "shell", "hangfire", "jobs" };` with `var journeys = new[] { "shell", "hangfire", "jobs", "sites" };`;
- after `case "jobs": await Jobs(); break;` add `case "sites": await Sites(); break;`;
- add this function just before `async Task Shot(string name)`:

```csharp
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
        if (await page.GetByRole(AriaRole.Row).CountAsync() == 0)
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
```

- [ ] **Step 2: Run the journey to verify it fails**

Run (PowerShell, repo root):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- sites
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Expected: `RESULT FAIL` with a timeout waiting for the `JobStreet` list item in the `Job sites` region (the section doesn't exist yet).

- [ ] **Step 3: Write the web code**

`web/src/pages/settings/SitesSection.tsx`:

```tsx
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ErrorText } from '@/components/form'
import { card, primaryButton, secondaryButton } from '@/components/styles'
import { getSites, openLoginWindow, resumeSite } from '@/lib/endpoints'
import { formatDateTime } from '@/lib/format'
import type { SitePauseReason, SiteState } from '@/lib/types'

const pauseText: Record<SitePauseReason, string> = {
  Captcha: 'CAPTCHA or unusual-activity check',
  LoggedOut: 'logged out',
  RepeatedFailures: 'pages kept failing (the site may have changed its layout)',
}

export function SitesSection() {
  const sites = useQuery({ queryKey: ['sites'], queryFn: getSites, refetchInterval: 10_000 })

  return (
    <section aria-labelledby="sites-heading" className={`${card} space-y-3`}>
      <div>
        <h2 id="sites-heading" className="font-semibold">
          Job sites
        </h2>
        <p className="text-sm text-slate-600">
          LeaveNow searches in its own Chrome window. To log in, click Open login window, sign in by hand in the
          window that opens, then close it. LeaveNow never sees or stores your password.
        </p>
      </div>
      {sites.isPending ? (
        <p>Loading…</p>
      ) : sites.isError ? (
        <ErrorText error={sites.error} />
      ) : (
        <ul className="divide-y divide-slate-200">
          {sites.data.map((site) => (
            <SiteRow key={site.site} site={site} />
          ))}
        </ul>
      )}
    </section>
  )
}

function SiteRow({ site }: { site: SiteState }) {
  const queryClient = useQueryClient()
  const login = useMutation({ mutationFn: openLoginWindow })
  const resume = useMutation({
    mutationFn: resumeSite,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['sites'] }),
  })

  return (
    <li aria-label={site.displayName} className="space-y-1 py-3 text-sm">
      <div className="flex flex-wrap items-center gap-3">
        <span className="font-medium">{site.displayName}</span>
        <span className={site.isPaused ? 'text-red-700' : 'text-green-700'}>{statusText(site)}</span>
        <span className="ml-auto flex gap-2">
          <button
            type="button"
            className={secondaryButton}
            disabled={login.isPending}
            onClick={() => login.mutate(site.site)}
          >
            Open login window
          </button>
          {site.isPaused && (
            <button
              type="button"
              className={primaryButton}
              disabled={resume.isPending}
              onClick={() => resume.mutate(site.site)}
            >
              Resume
            </button>
          )}
        </span>
      </div>
      <p className="text-slate-600">{site.lastScanAt ? `Last scan ${formatDateTime(site.lastScanAt)}` : 'Not scanned yet'}</p>
      {site.isPaused && site.pauseReason === 'LoggedOut' && (
        <p className="text-slate-600">Log in again with Open login window, then click Resume.</p>
      )}
      {site.consecutiveFailures > 0 && site.lastError && (
        <p className="text-slate-600">
          Failed {site.consecutiveFailures} time(s) in a row. Last error: {site.lastError}
        </p>
      )}
      {login.isSuccess && (
        <p role="status" className="text-green-700">
          Opening the login window on this PC. Close it when you have logged in.
        </p>
      )}
      {(login.isError || resume.isError) && <ErrorText error={login.error ?? resume.error} />}
    </li>
  )
}

function statusText(site: SiteState) {
  if (!site.isPaused || !site.pauseReason) return 'Active'
  const until = site.pausedUntil ? `until ${formatDateTime(site.pausedUntil)}` : 'until you resume it'
  return `Paused: ${pauseText[site.pauseReason]}, ${until}`
}
```

Replace `web/src/pages/SettingsPage.tsx` with:

```tsx
import { AnswerBankSection } from './settings/AnswerBankSection'
import { PreferencesSection } from './settings/PreferencesSection'
import { SavedSearchesSection } from './settings/SavedSearchesSection'
import { SitesSection } from './settings/SitesSection'

export default function SettingsPage() {
  return (
    <div className="space-y-6">
      <PreferencesSection />
      <SavedSearchesSection />
      <SitesSection />
      <AnswerBankSection />
    </div>
  )
}
```

- [ ] **Step 4: Build and lint**

Run (in `web/`): `npm run build && npm run lint`
Expected: `✓ built in …` and oxlint exits with code 0 and lists no warnings or errors.

- [ ] **Step 5: Document the feature for the verify skill**

`.claude/skills/verify-leavenow/features/job-sites.md`:

````markdown
# Job sites (Settings)

The **Job sites** section of Settings lists LinkedIn and JobStreet with their state: `Active`, or `Paused` with the reason and until when; when each was last scanned; and, after failed page loads, how many in a row and the last error. **Open login window** queues a job that opens the site's login page in LeaveNow's own Chrome window so the user can log in by hand. **Resume** (only while paused) clears the pause. Sources: `web/src/pages/settings/SitesSection.tsx`, `src/LeaveNow.Api/Endpoints/SiteEndpoints.cs`, `src/LeaveNow.Core/Sites/SiteState.cs`, `src/LeaveNow.Infrastructure/Browser/`.

## Sub-features

- Pause rules (`DiscoveryPolicy.PauseRuleFor`): a CAPTCHA or "unusual activity" page pauses the site for 24 h; the login page pauses it until resumed; 3 failed page loads in a row pause it until resumed. Each failure saves `data/debug/<UTC time>-<site>-<search|details>.html` and `.png`.
- `GET /api/sites`; `POST /api/sites/{site}/resume` returns the site (200); `POST /api/sites/{site}/login` queues `BrowserJobs.OpenLoginAsync` on the `browser` queue (202). An unknown site is a 404.
- The login job holds the single browser worker until the user closes the window or 15 minutes pass, so no scan can navigate away mid-login.

## How to get to it (user POV)

Settings → Job sites.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- sites
```

Steps: open Settings; if JobStreet isn't paused yet, run the `jobs` setup (preferences, a saved search, **Scan now**) or just click **Scan now** when jobs already exist; in the **Job sites** region expect JobStreet `Paused: CAPTCHA…` (up to 90 s) and LinkedIn `Active` with `Last scan`; click JobStreet's **Resume**; expect `Active`, also after a reload, and no **Resume** button.

End state that proves it: `RESULT PASS`, the section text in `journey.log`, and screenshots `paused` and `resumed`. Side effect check:

```powershell
docker compose exec -T postgres psql -U leavenow -d <database from run.json> -c 'SELECT "Site", "PauseReason", "ConsecutiveFailures", "LastScanAt" FROM "SiteStates"'
```

shows JobStreet with no pause reason and 0 failures, and both sites with a `LastScanAt`.

## Gotchas

- **Open login window is not driven by any journey.** It opens a visible Chrome window at the real site, which a verification run must not do. Check it by hand (milestone 2a plan, Task 13): the window opens at the site's login page, has its own profile (no bookmarks or extensions), and the Hangfire job ends when you close it.
- In a verification run the browser profile lives in `.verify/<runId>/data/browser-profile`, never the user's logged-in one.
- The fixture JobStreet re-pauses on every scan. The journey scans only when JobStreet isn't already paused, so a scan can't re-pause it after **Resume**. Run `jobs` before `sites` in the same launch, or `sites` alone.
````

In `.claude/skills/verify-leavenow/features/README.md`, add after the `jobs.md` row:

```markdown
| Job sites (login, pause, resume) | Web | `sites` | [job-sites.md](job-sites.md) |
```

In `.claude/skills/verify-leavenow/SKILL.md`, after the `jobs` table row, add:

```markdown
| `sites` | [job-sites](features/job-sites.md) | Settings shows JobStreet paused by the fixture CAPTCHA and LinkedIn active with a last-scan time; **Resume** makes JobStreet active, also after a reload |
```

- [ ] **Step 6: Run the journeys to verify they pass**

Run (PowerShell, repo root):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- sites
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- sites
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Expected: all three runs end with `RESULT PASS` (the second launch proves `sites` also works on its own). Check `paused.png` shows JobStreet paused with the CAPTCHA reason and `resumed.png` shows it Active.

- [ ] **Step 7: Commit**

```bash
git add web/src .claude/skills/verify-leavenow
git commit -m "Show site state in Settings with login and resume"
```

---

### Task 13: End-to-end check, docs and page captures for milestone 2b

**Files:**
- Modify: `README.md`

**Data shape:** No new code. The deliverables are a verified milestone, an updated README, and, made by the user on their own PC, the scrubbed real pages that milestone 2b starts from: `src/LeaveNow.Api/data/captures/scrubbed/<site>-<kind>-<UTC time>.html` and `.json`.

**Interfaces:**
- Consumes: everything above.
- Produces: the capture set listed in Step 4, and the README sections below.

- [ ] **Step 1: Run the full automated suite**

Run: `dotnet test LeaveNow.slnx`, then in `web/`: `npm run build && npm run lint`
Expected: all .NET test projects pass (Core 114, Infrastructure 63, Api 33), and the frontend builds and lints clean.

- [ ] **Step 2: Run every verification journey on a fresh launch**

Run (PowerShell, repo root):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- shell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- hangfire
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- sites
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Expected: four `RESULT PASS` lines.

- [ ] **Step 3: Manual check with the real Chrome window**

This needs the user at the PC, because it opens a visible Chrome window at the real sites and the user logs in by hand. If the user isn't available, stop here and ask. Never type or store a site password.

Start the API (`dotnet run --project src/LeaveNow.Api --launch-profile http`) and the web app (`npm run dev --prefix web`), then at http://localhost:5173:

1. **Settings → Job sites.** Expected: LinkedIn and JobStreet both `Active` and `Not scanned yet`.
2. Click **Open login window** for LinkedIn. Expected: the green "Opening the login window…" line, then within a few seconds a Chrome window with no bookmarks or extensions opens at `https://www.linkedin.com/login`. The user logs in by hand and closes the window. Expected: the Hangfire dashboard (http://localhost:5272/hangfire) shows `BrowserJobs.OpenLoginAsync` under **Succeeded**, processed by the `BROWSER` server, and `src/LeaveNow.Api/data/browser-profile/` exists.
3. Same for JobStreet. Expected: the window opens at `https://my.jobstreet.com/`; the user clicks **Sign in**, logs in, and closes the window.
4. Click **Open login window** for LinkedIn again. Expected: LinkedIn opens already logged in (it moves on from the login page to the feed), which proves the profile kept the session. Close the window.
5. **Jobs → Scan now.** Expected: "Scan queued", then within seconds `Last scan finished <now>. Next automatic scan after <2 to 4 hours later>.` No jobs appear, because the real site readers come in milestone 2b. Hangfire shows `DiscoveryJobs.ScanNowAsync` succeeded on the `BROWSER` server.
6. Hangfire → **Recurring Jobs** shows `discovery` with cron `*/15 * * * *`. Click **Trigger now**. Expected: a `DiscoveryJobs.TickAsync` job succeeds on the `BROWSER` server (on the `browser` queue) without scanning, because the next scan isn't due yet.
7. Run `curl -X POST http://localhost:5272/api/discovery/scan`. Expected: HTTP 403 "Missing X-LeaveNow header."

- [ ] **Step 4: Capture real pages for milestone 2b (the user does this)**

With the API from Step 3 still running and both sites logged in, the user captures six pages. For each one: find the page in their everyday browser, copy the address from the address bar, and run in PowerShell (changing `site`, `kind` and `url`):

```powershell
$headers = @{ 'X-LeaveNow' = '1' }
$body = @{ site = 'LinkedIn'; kind = 'SearchResults'; url = '<page address>' } | ConvertTo-Json
Invoke-RestMethod -Method Post http://localhost:5272/api/dev/captures -Headers $headers -ContentType 'application/json' -Body $body
```

LeaveNow's Chrome window opens the page, waits 5 seconds, saves it and closes. Captures run one at a time on the browser queue; wait for each window to close before the next.

| # | `site` | `kind` | Page |
|---|---|---|---|
| 1 | `LinkedIn` | `SearchResults` | LinkedIn Jobs search results for one of your saved searches (address starts `https://www.linkedin.com/jobs/search/`) |
| 2 | `LinkedIn` | `JobDetails` | A listing with an **Easy Apply** button (`https://www.linkedin.com/jobs/view/<id>/`) |
| 3 | `LinkedIn` | `JobDetails` | A listing whose button says **Apply** and leaves LinkedIn |
| 4 | `JobStreet` | `SearchResults` | JobStreet Malaysia search results for the same keywords (address starts `https://my.jobstreet.com/`) |
| 5 | `JobStreet` | `JobDetails` | A listing with **Quick apply** |
| 6 | `JobStreet` | `JobDetails` | A listing whose apply button goes to the company's own site |

If a capture shows a login page, a CAPTCHA or an "unusual activity" page instead of the job page, keep it: it shows milestone 2b what those pages look like. Note which file it is.

Expected: six `CaptureJobs.CaptureAsync` jobs under **Succeeded** in Hangfire, and these files under `src/LeaveNow.Api/data/captures/` (git-ignored; nothing under `data/` is ever committed):

- `raw/`: `linkedin-search-results-<UTC time>.html`/`.png`/`.json`, two `linkedin-job-details-<UTC time>` sets, `jobstreet-search-results-<UTC time>` and two `jobstreet-job-details-<UTC time>` sets. Exactly what the browser showed, including the user's name. They never leave the PC.
- `scrubbed/`: the same six names as `.html` and `.json` only (no screenshots), with scripts, form tokens, LinkedIn member IDs, email addresses and the user's name, email and phone removed.

Then the user opens each `scrubbed/*.html` in a text editor and searches for their full name, first name, email and phone number. If any of them appears, that file must not be used: delete it and tell the milestone 2b planner. If a capture job failed with "Personal data survived scrubbing", only its raw copy exists; capture a different listing instead.

Milestone 2b's plan copies the checked `scrubbed/` files into `tests/LeaveNow.Infrastructure.Tests/Sites/Fixtures/<site>/` and writes the adapters against them.

- [ ] **Step 5: Update the README**

In `README.md`, replace the line that starts `> **Status:**` with:

```markdown
> **Status:** Milestones 1 (profile & preferences) and 2a (discovery foundation) are done. Set up your profile, preferences and saved searches, log in to LinkedIn and JobStreet in LeaveNow's own Chrome window, and scan from the Jobs page. The LinkedIn and JobStreet readers arrive in milestone 2b; until then a scan finds nothing. Scoring, Telegram, tailoring and applying come later (see `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10).
```

Replace the line

```markdown
The database lives in the Docker volume. Local files (uploaded resumes, the Chrome login profile) go in `src/LeaveNow.Api/data/`, which git ignores.
```

with

```markdown
The database lives in the Docker volume. Local files go in `src/LeaveNow.Api/data/`, which git ignores: uploaded resumes, LeaveNow's Chrome profile (`browser-profile/`), screenshots and HTML of failed page loads (`debug/`), and captured site pages (`captures/`).
```

Add this section after "## API conventions" (before "## Capturing pages for the site adapters"):

```markdown
## Job discovery

- **Log in once per site.** Settings → Job sites → **Open login window**. LeaveNow's own Chrome window opens (its profile is `data/browser-profile`, separate from your everyday Chrome). Log in by hand, then close the window. LeaveNow never sees, stores or types your password.
- **Scans** run on their own every 2 to 4 hours while the API runs, or when you click **Scan now** on the Jobs page. A scan reads 1 to 3 result pages per enabled saved search, stores at most 15 new listings per site, skips listings it already has and reposts of jobs seen in the last 30 days, and pauses 5 to 15 seconds before each page load.
- **Screening** needs no AI. It rejects jobs from companies you skip, jobs that mention a word you skip, jobs whose top salary is below your minimum (only when the listing shows a salary in your currency), and jobs asking for more years of experience than your maximum. The Jobs page shows each reason.
- **Pauses.** A CAPTCHA or "unusual activity" page pauses that site for 24 hours. Its login page pauses it until you log in again and click **Resume**. Three failed page loads in a row pause it until you click **Resume**. LeaveNow never tries to get past a CAPTCHA. Each failed page load saves a screenshot and the page's HTML to `data/debug/`.
- Until milestone 2b adds the LinkedIn and JobStreet readers, a scan finds nothing.
```

- [ ] **Step 6: Commit**

```bash
git add README.md
git commit -m "Document milestone 2a: discovery, site login and page captures"
```
