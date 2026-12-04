# LeaveNow

Finds jobs on LinkedIn and JobStreet that fit your resume and preferences, scores them with Claude, sends anything scoring 70 or more to Telegram, and on **GO** tailors your resume to that job and applies.

> **Status:** Milestones 1 (profile & preferences) and 2 (discovery & screening) are done. Set up your profile, preferences and saved searches, log in to LinkedIn and JobStreet in LeaveNow's own Chrome window, and scan from the Jobs page. A scan reads both sites and lists the jobs it finds with their screening results. Scoring, Telegram, tailoring and applying come later (see `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10).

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
```

### Telegram bot

LeaveNow sends each job scoring 70 or more to Telegram, where you answer GO, NO GO or Later. Without a bot token it runs as before and sends nothing.

1. In Telegram, open @BotFather, send `/newbot` and follow its questions. It replies with a token like `123456789:AA...`.
2. Set the token, then restart the API:
   ```powershell
   dotnet user-secrets set "Telegram:BotToken" "<token from @BotFather>" --project src/LeaveNow.Api
   ```
   Settings → Telegram now says **Waiting for /start**.
3. Send `/start` to your bot. It replies with your chat ID.
4. Set the chat ID, then restart the API again:
   ```powershell
   dotnet user-secrets set "Telegram:ChatId" "<the ID the bot sent>" --project src/LeaveNow.Api
   ```
   Settings → Telegram now says **Connected**, and `/start` answers with the command list.

The bot ignores every chat except that ID, so a typo in it silences the bot: if nothing arrives, send `/start` again and compare the ID. A token in the wrong format stops the API at startup with "Bot token invalid"; a revoked token shows in the API log as failed polling.

What it does:

- **Alerts.** Every `Scored` job is sent once, best score first, with its score, reasons and link, and becomes `Notified`. If Telegram is unreachable, alerts wait and go out once it answers again. The first run sends every job already scored.
- **Buttons.** GO makes the job `Approved` (tailoring comes in milestone 5), NO GO makes it `Declined`, Later keeps it `Notified`. The message changes to show your answer, and a second tap changes nothing.
- **Notices.** A paused site, and Claude calls that keep failing (at most one warning a day).
- **Commands.** `/status` (job counts, scans, sites), `/pending` (re-sends up to 10 jobs waiting for an answer), `/scan` (Scan now), `/pause` and `/resume` (stop and restart automatic scans; the Jobs page shows the pause and has a Resume button).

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

The database lives in the Docker volume. Local files go in `src/LeaveNow.Api/data/`, which git ignores: uploaded resumes, LeaveNow's Chrome profile (`browser-profile/`), screenshots and HTML of failed page loads (`debug/`), and captured site pages (`captures/`).

## Background jobs

Two Hangfire servers run in the API:

- `general`: the `default` queue, with several workers, for scoring, tailoring and Telegram.
- `browser`: the `browser` queue, with **one** worker, so only one Playwright job uses the Chrome profile at a time. Scans, the login window and page captures run here. Every job class that drives the browser marks its methods `[Queue(BrowserQueue.Name)]` and `[AutomaticRetry(Attempts = 0)]`; `BrowserQueueTests` fails if one doesn't.

`telegram-flush` runs every minute (and right after a job is scored) and sends unsent alerts and notices. The Telegram bot itself listens outside Hangfire, in the API process.

Discovery is the recurring job `discovery`. It fires every 15 minutes and scans only when the next scan is due, 2 to 4 hours (at random) after the last one finished. **Scan now** on the Jobs page queues a scan at once. Set `"Discovery": { "AutoScan": false }` to stop automatic scans; startup then removes the recurring job. Pacing and pause limits live in `src/LeaveNow.Core/Discovery/DiscoveryPolicy.cs` and can be overridden under `Discovery:Policy`, for example `"MaxNewJobsPerSiteRun": 10`.

## API conventions

- Every non-GET request under `/api` must send the header `X-LeaveNow: 1` (the web app does this). This stops other websites open in your browser from changing your data.
- JSON is camelCase; enums are strings.
- Uploaded resumes are saved to `data/resumes/original.pdf` under the API folder.

## Job discovery

- **Log in once per site.** Settings → Job sites → **Open login window**. LeaveNow's own Chrome window opens (its profile is `data/browser-profile`, separate from your everyday Chrome). Log in by hand, then close the window. LeaveNow never sees, stores or types your password.
- **Scans** run on their own every 2 to 4 hours while the API runs, or when you click **Scan now** on the Jobs page. A scan reads 1 to 3 result pages per enabled saved search, stores at most 15 new listings per site, skips listings it already has and reposts of jobs seen in the last 30 days, and pauses 5 to 15 seconds before each page load.
- **Screening** needs no AI. It rejects jobs from companies you skip, jobs that mention a word you skip, jobs whose top salary is below your minimum (only when the listing shows a salary in your currency), and jobs asking for more years of experience than your maximum. The Jobs page shows each reason.
- **Pauses.** A CAPTCHA or "unusual activity" page pauses that site for 24 hours. Its login page pauses it until you log in again and click **Resume**. Three failed page loads in a row pause it until you click **Resume**. LeaveNow never tries to get past a CAPTCHA. Each failed page load saves a screenshot and the page's HTML to `data/debug/`.

## Capturing pages for the site adapters

The LinkedIn and JobStreet readers are written and tested against real pages saved this way (see `tests/LeaveNow.Infrastructure.Tests/Sites/Fixtures/`). When a site changes its layout, capture the new page and add its scrubbed copy as a fixture. With the API running in Development (the `http` launch profile):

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

### Walking an apply form

The apply form fillers are written from captures of each step of real apply forms. You walk the form by hand and never submit it:

1. Log in to the site as in step 1 above, and make sure your profile has your full name, email and phone.
2. On **Settings → Capture an apply form** (shown only when the web app runs in development), choose the site, paste the job's page address and click **Open job page**. LeaveNow's Chrome window opens that page.
3. In that window, click **Apply** (Easy Apply on LinkedIn) and fill the first step by hand.
4. In the dashboard, click **Capture this step**. It saves the page as it is now, without clicking or navigating, and shows the saved file's name. Besides your name, email and phone, the scrubbed copy has the answers you typed into the form removed.
5. Click **Next** in the form and repeat step 4 for every step, including the review step.
6. **Do not click Submit.** Close the form (Discard on LinkedIn), then close the window. LeaveNow keeps the window open for at most an hour.
7. The captures are named `<site>-apply-form-<UTC time>` in `captures/raw/` and `captures/scrubbed/`. Before copying a scrubbed file anywhere, open it in a text editor and search for your name, email and phone.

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
