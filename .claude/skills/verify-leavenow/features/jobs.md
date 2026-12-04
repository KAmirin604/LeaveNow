# Jobs page and discovery

The home page (`/`) lists the jobs discovery has stored, best score first ([scoring](scoring.md)): score, title (opens the listing in a new tab), company, location, salary as the site shows it (or "Not shown"), site, status and, for a rejected job, the reason. A **Status** filter narrows it to Notified, Approved, Declined, Scored, Below threshold, Screened, Rejected or Discovered. The **Scanning** panel above it says whether a scan is running, when the last one finished and when the next automatic one is due, or that automatic scans are paused (Telegram `/pause`), with a **Resume** button then; **Scan now** queues a scan. Sources: `web/src/pages/JobsPage.tsx`, `src/LeaveNow.Api/Endpoints/JobEndpoints.cs`, `src/LeaveNow.Api/Endpoints/DiscoveryEndpoints.cs`, `src/LeaveNow.Infrastructure/Discovery/`.

## Sub-features

- **Scan now:** `POST /api/discovery/scan` queues `DiscoveryJobs.ScanNowAsync` on the `browser` queue and returns 202. The panel shows "Scanning now…" while `lastStartedAt` is later than `lastFinishedAt`.
- **A scan:** for each site that isn't paused, finish jobs left in Discovered, then read 1-3 result pages per enabled saved search that includes the site, store at most 15 new listings per site, skip known IDs and reposts (same normalized title and company within 30 days), and pause 5-15 s before each page load after the first.
- **Screening (no AI):** skipped company, skipped word, top of the salary range below the minimum (only when a salary in the same currency is shown), more years required than the maximum. A job rejected on the results page is never opened.
- **Pause:** `POST /api/discovery/pause` and `/resume` set `ScanSchedule.Paused`, which the recurring tick checks; `GET /api/discovery` reports it as `paused`. Telegram `/pause` and `/resume` set the same flag. The `jobs` journey pauses through the API (pausing is a Telegram command, with no dashboard button), then clicks **Resume**.
- **List:** `GET /api/jobs?status=<status>`, newest first, at most 200 (the page then sorts by score); an unknown status is a 400 with `errors.status`. The page refetches every 10 s.

## How to get to it (user POV)

Open the app; Jobs is the home page. Preferences and saved searches are set on Settings.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- jobs
```

Steps: on Settings, fill **Companies to skip (comma-separated)** with `Globex` and **Minimum monthly salary** with `8000`, click **Save preferences** and expect `Saved`; type `Backend developer` in **Keywords** and click **Add search**; click the **Jobs** link, click **Scan now** and expect the status `Scan queued`; wait (up to 90 s) for 6 table rows (header plus 5 jobs) and for `Last scan finished`; expect the Acme row `Scored` (it passes screening, then the fixture scorer scores it), the Globex row `Excluded company: Globex` and the Initech row `Salary below MYR 8,000/month`; choose **Status → Rejected** and expect 3 rows and no Acme row; choose **Status → Notified** and expect `No notified jobs.` (no bot token in a verification run, so nothing is sent); pause through `POST /api/discovery/pause`, reload, expect the Scanning bar to say `Automatic scans are paused.`, click its **Resume** and expect `Automatic scans are off.` with no Resume button, also after a reload.

End state that proves it: `RESULT PASS`, the jobs table copied into `journey.log`, and screenshots `settings`, `jobs`, `rejected`, `notified`, `paused` and `resumed`. Side effect check:

```powershell
docker compose exec -T postgres psql -U leavenow -d <database from run.json> -c 'SELECT "ExternalId", "Status", "RejectReason" FROM "Jobs" ORDER BY "Id"'
```

shows `fixture-li-1 | Scored`, `fixture-li-2 | Rejected | Excluded company: Globex`, `fixture-li-3 | Rejected | Salary below MYR 8,000/month: RM 3,000 - 4,000 per month`, `fixture-li-4 | BelowThreshold` and `fixture-li-5 | BelowThreshold`.

## Gotchas

- Verification runs never reach LinkedIn or JobStreet: `launch.ps1` points `Discovery:FixtureFile` at `fixtures/sites.json`, turns `Discovery:AutoScan` off and cuts the page delay to at most 1 s. The fixture LinkedIn has five jobs: the three above plus Platform Engineer (Hooli) and Data Analyst (Umbrella), which pass screening and exist for the `scoring` journey; the fixture JobStreet answers every search with a CAPTCHA, which the `sites` journey relies on.
- Run `jobs` once per launch. It saves preferences and adds a saved search every time, and it waits for the first `Last scan finished`, which only proves this scan finished on a fresh run.
- In the user's own app there are no real site readers until milestone 2b, so a scan there stores nothing.
