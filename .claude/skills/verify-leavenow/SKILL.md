---
name: verify-leavenow
description: Launch an isolated LeaveNow instance (ASP.NET Core API + React/Vite web app), drive it in headless Chrome the way a user does, and capture screenshot evidence. Use to prove a LeaveNow change works in the real app, before claiming a UI or API change is done, or when asked to verify, run, or screenshot LeaveNow.
---

# Verify LeaveNow

LeaveNow is a single-user job-search app. The user touches a **React web app** (primary surface, http://localhost:5173 in dev) backed by an **ASP.NET Core API** with a **Hangfire dashboard**. This skill starts a separate copy of both on its own ports and its own data folder, drives it with Playwright, and keeps the evidence.

All commands run from the repo root in PowerShell (Windows). Scripts live in `.claude/skills/verify-leavenow/scripts/`.

## Isolation

Each run lives in `.verify/<runId>/` (git-ignored) and uses ports **5372** (API) and **5373** (web). The user's own dev instance (ports 5272/5173, data in `src/LeaveNow.Api/data/`) is never touched, so you can verify while the user has the app open. Only one verification run can use the default ports at a time; `launch.ps1` refuses if a port is taken. For a second simultaneous run pass `-ApiPort`/`-WebPort` and the `runId` to every later script.

The API runs in `Development`, so it reads the user's .NET user-secrets (e.g. `Claude:ApiKey`). Anything that calls Claude uses the user's real key and costs money; journeys in this skill don't.

## Launch

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
```

It builds the API, then starts `LeaveNow.Api.dll` and Vite, each inside a hidden `cmd.exe` that writes its logs. It points the API's databases and `Storage:DataDirectory` at `.verify/<runId>/data/`, and points Vite's proxy at the run's API via `LEAVENOW_API_URL`. The API applies EF migrations before it listens, so the database starts empty and migrated.

The servers are started through the Windows shell so they don't inherit the caller's output pipe. That's why it's safe to call `launch.ps1` from Bash or pipe its output: it returns as soon as the app is ready. Don't change it back to `Start-Process -RedirectStandardOutput`; with that, a piped caller hangs until the servers exit.

**Ready** = the script prints `READY runId=<id> web=http://localhost:5373 ...`. It only prints that after `/api/health` returns `status=ok database=ok` both directly and through the Vite proxy. Timeout or a process exiting early throws, with the tail of the log.

Logs: `.verify/<runId>/api.log`, `api.err.log`, `web.log`, `web.err.log`. Run metadata (PIDs, ports, paths): `.verify/<runId>/run.json`. The latest run's id is in `.verify/current.txt`.

## Doctor

Run first whenever anything looks off. Read-only, exit 0 = worth driving:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/doctor.ps1
```

Checks: both recorded PIDs are alive and are `dotnet`/`node`; each port is owned by its recorded PID; health through the proxy is `ok/ok`; the run's own `leavenow.db` exists. Pass `-RunId <id>` for a run other than the current one.

## Drive

Scripted journeys, headless, using the installed Google Chrome (`Channel = "chrome"`, no browser download):

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- <journey> [runId]
```

| Journey | Feature | Proves |
|---|---|---|
| `shell` | [app-shell](features/app-shell.md) | App loads, header shows `API: ok`, each nav link routes and becomes `aria-current="page"` |
| `hangfire` | [background-jobs](features/background-jobs.md) | Dashboard reachable through the web app; servers `general` and `browser` registered; `browser` has exactly 1 worker |

Exit code 0 = PASS. The first run restores `Microsoft.Playwright` and takes ~1 minute.

**Adding a journey:** add a `case` and an `async Task` in `drive.cs` next to the existing ones, plus a row above and a feature file. Use stable handles in this order: ARIA role + accessible name (`page.GetByRole(AriaRole.Link, new() { Name = "Profile", Exact = true })`), `aria-*` attributes, route paths, visible text the user reads. Never coordinates. Assert with `Assertions.Expect(...)` (auto-waits) and call `Shot("<name>")` after each meaningful action.

**Exploratory driving** (no script): open `http://localhost:5373` in the Claude browser pane (`mcp__Claude_Browser__navigate`) and use `read_page`/`find` for refs. Save proof by turning what you did into a journey.

**API only:** the API is plain HTTP at `http://localhost:5372`. Any non-GET request under `/api` must send `X-LeaveNow: 1` (once milestone 1 lands), otherwise 403:

```powershell
Invoke-RestMethod http://localhost:5373/api/health
```

## Evidence

Each journey writes `.verify/<runId>/evidence/<HHmmss>-<journey>/`:
- `NN-<step>.png`: full-page screenshot after each step (`failure.png` on failure)
- `journey.log`: every action, what was asserted, the result line `RESULT PASS` / `RESULT FAIL <reason>`

Proof standards:
- Drive the real user path: click the nav link, upload through the file input, press the Save button. Don't call internal setters, seed the DB by hand, or hit test-only endpoints to make a journey pass.
- Capture the action **and** the resulting state: screenshot after each step, and assert the end state (URL, `aria-current`, saved values after a reload).
- Check side effects too: rows in `.verify/<runId>/data/leavenow.db`, files under `.verify/<runId>/data/` (e.g. `resumes/original.pdf`), jobs in the Hangfire dashboard.
- Mocks only at a real production boundary. Journeys run against the real API and real SQLite. Claude, Telegram, LinkedIn and JobStreet are the external boundaries.
- A "dry run" mode (planned for applying) must be verified by observation: confirm no submit request left the browser, not just that the flag was set.

When you report, quote the `RESULT` line and link the evidence folder.

## Cleanup

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
```

Stops only the two PIDs in `run.json` (and only if they're still `dotnet`/`node`), deletes `.verify/<runId>/data/`, clears `current.txt`. **Keeps** `evidence/`, logs and `run.json`. Run it after every run, including failed ones. Never `Stop-Process -Name dotnet` or `node`: the user's own dev servers use the same executables.

Old evidence can be deleted by hand: `Remove-Item -Recurse .verify\<runId>`.

## Feature map

[features/README.md](features/README.md) lists every user-facing feature and how to prove it. A proof that drives one convenient entry point is incomplete when the map lists others. When a feature changes, update its file and journey in the same change (`/pstack:maintain-verification-skill`).
