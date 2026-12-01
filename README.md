# LeaveNow

Finds jobs on LinkedIn and JobStreet that fit your resume and preferences, scores them with Claude, sends anything scoring 70 or more to Telegram, and on **GO** tailors your resume to that job and applies.

> **Status:** Milestone 1 (profile & preferences) is done: upload your resume on the Profile page and set preferences, saved searches and saved answers on the Settings page. Discovery, scoring, Telegram, tailoring and applying come in later milestones (see `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10).

## Layout

| Path | What |
|---|---|
| `src/LeaveNow.Core` | Domain types (`JobPosting`, `JobStatus`, …). No dependencies. |
| `src/LeaveNow.Infrastructure` | EF Core (PostgreSQL), Playwright, Claude, Telegram, QuestPDF, PdfPig. |
| `src/LeaveNow.Api` | ASP.NET Core host: minimal API endpoints + Hangfire. |
| `tests/` | xUnit tests for Core, Infrastructure and the API. |
| `web/` | React + Vite + TypeScript, TanStack Query, Tailwind. |
| `docker-compose.yml` | The PostgreSQL 17 database. |

## Prerequisites

- .NET SDK 10 (pinned in `global.json`)
- Node 20+
- Docker Desktop, running

## First-time setup

```powershell
docker compose up -d
dotnet tool restore
cd web; npm install; cd ..
```

`docker compose up -d` starts PostgreSQL on `127.0.0.1:5433` (5433 because another Postgres container on this PC uses 5432) with a named volume, so data survives restarts. It restarts with Docker Desktop. The user, password and database are all `leavenow`. That fixed password is fine because the port is bound to loopback only and is unreachable from the network. Don't change the binding to `0.0.0.0` without changing the password.

The API creates its tables (and Hangfire's, in the `hangfire` schema) on startup. To start over with an empty database: `docker compose down -v`, then `docker compose up -d`.

Secrets live in .NET user-secrets, never in `appsettings.json`:

```powershell
dotnet user-secrets set "Claude:ApiKey" "<your key>" --project src/LeaveNow.Api
dotnet user-secrets set "Telegram:BotToken" "<token from @BotFather>" --project src/LeaveNow.Api
dotnet user-secrets set "Telegram:ChatId" "<your chat id>" --project src/LeaveNow.Api
```

## Run

```powershell
dotnet run --project src/LeaveNow.Api --launch-profile http
```

```powershell
npm run dev --prefix web
```

- App: http://localhost:5173 (proxies `/api` and `/hangfire` to the API)
- API health: http://localhost:5272/api/health
- Hangfire dashboard: http://localhost:5272/hangfire (only from this PC)

The database lives in the Docker volume. Local files (uploaded resumes, the Chrome login profile) go in `src/LeaveNow.Api/data/`, which git ignores.

## Background jobs

Two Hangfire servers run in the API:

- `general`: the `default` queue, with several workers, for scoring, tailoring and Telegram.
- `browser`: the `browser` queue, with **one** worker, so only one Playwright job uses the Chrome profile at a time. Scans, the login window and page captures run here. Every job class that drives the browser marks its methods `[Queue(BrowserQueue.Name)]` and `[AutomaticRetry(Attempts = 0)]`; `BrowserQueueTests` fails if one doesn't.

Discovery is the recurring job `discovery`. It fires every 15 minutes and scans only when the next scan is due, 2 to 4 hours (at random) after the last one finished. **Scan now** on the Jobs page queues a scan at once. Set `"Discovery": { "AutoScan": false }` to stop automatic scans; startup then removes the recurring job. Pacing and pause limits live in `src/LeaveNow.Core/Discovery/DiscoveryPolicy.cs` and can be overridden under `Discovery:Policy`, for example `"MaxNewJobsPerSiteRun": 10`.

## API conventions

- Every non-GET request under `/api` must send the header `X-LeaveNow: 1` (the web app does this). This stops other websites open in your browser from changing your data.
- JSON is camelCase; enums are strings.
- Uploaded resumes are saved to `data/resumes/original.pdf` under the API folder.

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

## Database migrations

```powershell
dotnet ef migrations add <Name> --project src/LeaveNow.Infrastructure --startup-project src/LeaveNow.Api --output-dir Persistence/Migrations
```

Migrations are applied automatically when the API starts.

## Tests

```powershell
dotnet test LeaveNow.slnx
```

Docker Desktop must be running. The tests start their own throwaway Postgres container (Testcontainers) and give each test a fresh database on it; they never touch the compose database.
