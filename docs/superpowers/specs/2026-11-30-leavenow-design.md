# LeaveNow — Design

**Date:** 2026-11-30
**Status:** Approved in brainstorming; awaiting spec review

## 1. Goal

A personal, single-user app that runs on the user's Windows PC and:

1. Searches LinkedIn and JobStreet for jobs that fit the user's resume and stated preferences.
2. Scores each job 0–100 with Claude and sends jobs scoring **≥ 70** to the user on **Telegram**.
3. On **GO**, generates a **tailored resume PDF** for that job and **applies** using the site's own apply form, filling in questions from a saved answer bank.

The user keeps the final say on every application. The user has accepted the risk that LinkedIn and JobStreet prohibit automation; the design limits that risk (daily cap, human-like pacing, visible browser, never bypassing CAPTCHAs) but does not remove it.

## 2. Decisions

| Topic | Decision |
|---|---|
| Apply mode | Assisted: auto-apply only after the user taps GO in Telegram |
| Messenger | Telegram bot (long polling, no public server) |
| Hosting | The user's own PC; runs only while the PC is on |
| AI | Claude API: `claude-haiku-5-5` for quick screening, `claude-sonnet-5-5` for full scoring and tailoring |
| Tailoring | Reword, reorder and select only, never inventing facts. Missing skills are reported in Telegram, never added to the resume |
| Apply scope | In-site only: LinkedIn Easy Apply and JobStreet's own form. External company sites → `NeedsManual` (link + PDF sent to the user) |
| Stack | .NET 10 (LTS), ASP.NET Core minimal APIs, EF Core + PostgreSQL (Npgsql, Postgres 17 in Docker Desktop via `docker-compose.yml`), Hangfire (PostgreSQL storage, `hangfire` schema in the same database), Microsoft.Playwright, Anthropic C# SDK, Telegram.Bot, QuestPDF, PdfPig; React + Vite + TypeScript, TanStack Query, React Router, Tailwind |
| Background jobs | Hangfire: queue `default` (several workers) for AI/Telegram/PDF; queue `browser` (**one** worker) for all Playwright work |

Rejected alternatives: Python scraping worker (two runtimes, still needs custom apply logic); Chrome extension (no background scanning, can't act on a Telegram GO); Quartz.NET (built for schedules rather than event-driven queues; no built-in retries or dashboard).

## 3. Solution layout

Already scaffolded (commit `c543231`):

| Path | Responsibility |
|---|---|
| `src/LeaveNow.Core` | Domain types, pipeline rules (screening, thresholds, status transitions, answer matching). No I/O, no package dependencies. Defines interfaces for the outside world. |
| `src/LeaveNow.Infrastructure` | Implementations: EF Core persistence, Playwright site adapters, Claude client, Telegram bot, QuestPDF renderer, PdfPig reader. |
| `src/LeaveNow.Api` | Host: minimal API endpoints for the React app, Hangfire servers and job registration, startup migrations. |
| `tests/*` | xUnit tests for Core and Infrastructure. |
| `web/` | React dashboard. |

Core interfaces (implemented in Infrastructure):

- `IJobSite`: `SearchAsync(SavedSearch)`, `GetDetailsAsync(url)`, `ApplyAsync(job, resumePdf, answerProvider, dryRun)`. One implementation per site (`LinkedInSite`, `JobStreetSite`).
- `IJobScorer`: `QuickScoreAsync(job, profile)`, `FullScoreAsync(job, profile)`.
- `IResumeTailor`: `TailorAsync(job, profile, score)` → tailored content; `VerifyAsync(tailored, profile)` → list of unsupported claims.
- `IResumeRenderer`: content → PDF bytes.
- `IResumeParser`: original PDF → `Profile` draft.
- `INotifier`: send alert / PDF / question / result; the Telegram implementation also receives button taps and replies.

## 4. Pipeline

Statuses (`JobStatus`):

```
Discovered → Screened → Scored → Notified → Approved → Tailored → Applying → Applied
    │           │          │          │                               │
 Rejected  BelowThreshold  │       Declined                    Failed / NeedsManual
```

Other transitions:
- The user may pick a `BelowThreshold` job manually from the dashboard (→ `Approved`).
- **Later** leaves the job `Notified`; it appears in `/pending` and the dashboard.
- **Cancel** on the tailored PDF (before applying starts) → `Declined`.
- **Retry** on a `Failed` job → back to the step that failed (`Approved` for tailoring failures, `Tailored` for apply failures).

1. **Discover**: a recurring Hangfire job (`browser` queue) runs every 2–4 h with a random offset. For each enabled `SavedSearch` and site: read the first 1–3 result pages, open each new listing, store title, company, location, salary text, posted date, description, apply type and URL. Duplicate check: unique `(Source, ExternalId)`, plus a fuzzy title + company match within 30 days to catch reposts.
2. **Screen**: no AI. Reject on excluded company, banned keyword, salary below floor (only when salary is shown), or required years above max. Store the reason.
3. **Score**: Haiku quick score; stop below `ScreeningCutoff` (50). Otherwise Sonnet full score with breakdown (skills, seniority, domain, location/salary), top 3 matches and missing skills. `≥ ScoreThreshold` (70) → `Scored`, else `BelowThreshold`.
4. **Notify**: Telegram alert with GO / NO GO / Later.
5. **Tailor** (on GO): Sonnet produces tailored content from `Profile` only. A verification pass lists any claim not supported by `Profile`; if any exist, regenerate once; if still failing, stop and tell the user. Render the PDF with QuestPDF and send it to Telegram with a Cancel button.
6. **Apply** (`browser` queue): respects `DailyApplyCap` (10) and waits 3–8 min between applications. Fill the form from `Profile`, `Preferences` and the answer bank; upload the tailored PDF. Unknown question → create a `PendingQuestion`, ask on Telegram, pause; resume when answered. Finish with a screenshot. External apply type → `NeedsManual`.

Rules:
- Only one Playwright task at a time (single-worker `browser` queue).
- Status is saved after every step; every step is safe to re-run.
- Playwright uses a persistent context in `data/browser-profile`, launched **headed** with the installed Chrome (`channel: "chrome"`), separate from the user's everyday Chrome profile.
- First-time login: a Settings page button opens that browser at the site's login page; the user logs in by hand. The app never stores or types site passwords.

## 5. Data model

PostgreSQL database `leavenow`, served by the `postgres` container in the repo's `docker-compose.yml` (loopback only, port 5433). One connection string, `ConnectionStrings:LeaveNow`, serves EF Core (`public` schema) and Hangfire (`hangfire` schema). Timestamps are `timestamptz` stored in UTC; the profile is one `jsonb` column; string lists are `text[]`. SQLite was dropped because `Hangfire.Storage.SQLite` crashed the test host intermittently.

| Entity | Fields (main) | Notes |
|---|---|---|
| `Profile` (single row) | Contact, summary, skills, roles (title, company, dates, bullets), education, projects, certifications as one JSON column; `OriginalResumePath`; `UpdatedAt` | The only source of facts for tailoring |
| `Preferences` (single row) | Excluded companies, banned keywords, salary floor, max years required, work mode, notice period, expected salary | |
| `SavedSearch` | Keywords, location, sites, enabled | |
| `AnswerBankEntry` | Normalised question, answer, source (Settings / Telegram), last used | |
| `JobPosting` | Existing fields + salary text, posted date, `SavedSearchId`, reject reason | |
| `JobScore` | Job, stage (Quick / Full), score, breakdown JSON, top matches, missing skills, model, created | |
| `TailoredResume` | Job (1:1), content JSON, PDF path, verified flag, unsupported claims | Regenerated, not versioned |
| `ApplicationAttempt` | Job, started, finished, outcome (Applied / Failed / NeedsManual / Cancelled), error, screenshot path, dry-run flag | One row per try |
| `PendingQuestion` | Job, question text, field type, options, Telegram message ID, answer, asked / answered | |
| `SiteState` | Site, paused until, pause reason, consecutive failures, `DryRunOnly` (default `true`) | Supports the pause rules in §7 and dry-run mode in §8 |

Files in `data/`: `resumes/original.pdf`, `resumes/{jobId}.pdf`, `screenshots/{jobId}-{attempt}.png`, `debug/`, `logs/`, `browser-profile/`.

The daily cap is computed: count of non-dry-run `ApplicationAttempt` rows started today (local time).

## 6. Telegram

- Setup: bot token and chat ID in user-secrets. `/start` from an unconfigured chat replies with that chat's ID. Every update from any other chat is ignored.
- Runs as a long-polling `BackgroundService` in the API (not a Hangfire job). Button taps update the database and enqueue Hangfire jobs.
- Callback data carries the job ID (`go:{id}`, `nogo:{id}`, `later:{id}`, `cancel:{id}`, `retry:{id}`, `done:{id}`, `ans:{questionId}:{option}`). A tap is processed only if the job is still in a status that accepts it, so repeated taps do nothing; after a tap the message is edited to show the decision.

| Message | Buttons |
|---|---|
| Job alert (title, company, location, salary, score + breakdown, top matches, missing skills, link) | GO · NO GO · Later |
| Tailored PDF + queue position | Cancel |
| Form question | One button per option; free-text answers by replying to the message |
| Applied + confirmation screenshot | — |
| Failed + reason + screenshot | Retry |
| Apply yourself (external link + PDF) | I applied |
| Site paused (logged out, CAPTCHA, layout broken) | — |

Commands: `/status`, `/pending`, `/scan`, `/pause`, `/resume`.

If the cap is reached, approved jobs stay queued for the next day and the user is told.

## 7. Error handling

| Failure | Handling |
|---|---|
| Claude API error / rate limit | Hangfire retries 3 times (1, 5, 15 min). Then the job stays in its status and shows in the dashboard; at most one Telegram warning per day. |
| Malformed Claude output | Structured JSON output, validated; one retry; then `Failed` with reason. |
| Verification finds unsupported claims | Regenerate once; then stop and send PDF + reason with Retry / Apply-myself. |
| Logged out | Detected by login page. That site's `SiteState` is paused; Telegram asks the user to log in. Other site continues. |
| CAPTCHA / "unusual activity" | Never bypassed. That site paused 24 h; user told. |
| Layout changed (selector not found) | Save screenshot + HTML to `data/debug/`, mark `Failed`. 3 consecutive failures on one site → pause the site. |
| Partially filled form | Never submitted. Close, mark `Failed`, offer Retry. |
| Restart / sleep mid-job | Hangfire resumes; an interrupted `Applying` job restarts the form from the beginning. |
| Telegram unreachable | Messages are sent from database state when it reconnects. |

Logging: Serilog (`Serilog.AspNetCore` + file sink), structured logs to daily rolling files in `data/logs/`; Hangfire dashboard (`/hangfire`, local only) for failed jobs.

## 8. Testing

- **Core unit tests:** screening filters, thresholds, status transitions, daily-cap count, answer matching.
- **Site adapter tests:** saved HTML snapshots of search results, job pages and apply forms, loaded into Playwright from files; no live site access. Every `data/debug/` capture of a broken page becomes a new snapshot test.
- **AI tests:** a fake Claude client with recorded responses for parsing and verification. A small set of real job + resume pairs is kept for manual runs against the live API, not part of the normal build.
- **PDF tests:** render, read back with PdfPig, assert content and 1–2 page length.
- **Telegram tests:** a fake client covers callbacks, repeated taps, replies and foreign chats.
- **Dry-run mode:** fills the form, stops before Submit, screenshots. Controlled by `SiteState.DryRunOnly`, which starts as `true` for each site; the user turns it off in Settings after checking the dry-run screenshots.

## 9. Out of scope

User accounts or authentication, multiple users, cloud hosting, WhatsApp, external company apply sites, resume versioning, cover letters, syncing across PCs.

## 10. Build order

Each milestone is usable on its own and gets its own implementation plan.

1. **Profile & preferences:** upload resume PDF → PdfPig + Claude → editable `Profile`; `Preferences`, `SavedSearch`, answer bank in the dashboard.
2. **Discovery & screening:** browser login setup, JobStreet adapter, LinkedIn adapter, dedupe, screening, Jobs page in the dashboard.
3. **Scoring:** quick + full scoring, score breakdown in the dashboard.
4. **Telegram:** bot setup, alerts, GO / NO GO / Later, commands.
5. **Tailoring:** tailored content, verification, QuestPDF template, PDF to Telegram.
6. **Applying:** dry-run first, then real submissions; answer bank lookups; pending questions; daily cap and pacing; site pause rules.
