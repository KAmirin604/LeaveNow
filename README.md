# LeaveNow

Finds jobs on LinkedIn and JobStreet that fit your resume and preferences, scores them with Claude, sends anything scoring 70 or more to Telegram, and on **GO** tailors your resume to that job and applies.

> Scaffold only: discovery, scoring, tailoring, Telegram and applying are not built yet.

## Layout

| Path | What |
|---|---|
| `src/LeaveNow.Core` | Domain types (`JobPosting`, `JobStatus`, …). No dependencies. |
| `src/LeaveNow.Infrastructure` | EF Core (SQLite), Playwright, Claude, Telegram, QuestPDF, PdfPig. |
| `src/LeaveNow.Api` | ASP.NET Core host: minimal API endpoints + Hangfire. |
| `tests/` | xUnit tests for Core and Infrastructure. |
| `web/` | React + Vite + TypeScript, TanStack Query, Tailwind. |

## Prerequisites

- .NET SDK 10 (pinned in `global.json`)
- Node 20+

## First-time setup

```powershell
dotnet tool restore
cd web; npm install; cd ..
```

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

Local data (SQLite databases, the Chrome login profile) goes in `src/LeaveNow.Api/data/`, which git ignores.

## Background jobs

Two Hangfire servers run in the API:

- `general`: the `default` queue, with several workers, for scoring, tailoring and Telegram.
- `browser`: the `browser` queue, with **one** worker, so only one Playwright job uses the Chrome profile at a time. Put every scrape and apply job on this queue.

## Database migrations

```powershell
dotnet ef migrations add <Name> --project src/LeaveNow.Infrastructure --startup-project src/LeaveNow.Api --output-dir Persistence/Migrations
```

Migrations are applied automatically when the API starts.

## Tests

```powershell
dotnet test LeaveNow.slnx
```
