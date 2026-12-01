# Background jobs dashboard

The Hangfire dashboard at `/hangfire` shows background servers, queued, failed and recurring jobs. The design relies on two servers: `general` (queue `default`, many workers) and `browser` (queue `browser`, exactly **one** worker, so only one Playwright job uses the Chrome profile at a time). Source: `src/LeaveNow.Api/Program.cs`.

## Sub-features

- Servers page (`/hangfire/servers`): one row per server with Name, Workers, Queues, Started, Heartbeat.
- Recurring Jobs: in the user's app, `discovery` (cron `*/15 * * * *`, calling `DiscoveryJobs.TickAsync`). Verification runs turn automatic scans off, so there it's absent.
- Jobs: scans (`DiscoveryJobs.ScanNowAsync`), login windows (`BrowserJobs.OpenLoginAsync`) and page captures (`CaptureJobs.CaptureAsync`) all appear on the `browser` queue. Browser jobs never retry on their own.
- Local-only: Hangfire's default authorization allows only requests from this PC.

## How to get to it (user POV)

Open `http://localhost:5173/hangfire` in dev (the Vite proxy forwards it to the API). In a verification run that's `http://localhost:5373/hangfire`.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- hangfire
```

Steps: open `/hangfire/servers` through the web app, expect title containing `Hangfire Dashboard`, expect exactly 2 rows in `table tbody tr`, rows mentioning `general` and `browser`, and the `BROWSER` row's Workers cell equal to `1`.

End state that proves it: `RESULT PASS`, the servers table copied into `journey.log`, and `01-servers.png`.

## Gotchas

- Server names show upper-cased with the API's PID (`BROWSER:41460`), so match case-insensitively.
- Right after launch the servers may take a second to register; `ToHaveCountAsync(2)` waits up to Playwright's default 5 s.
- Hangfire stores its state in the `hangfire` schema of the run's own database (`leavenow_verify_<runId>`), so each run starts with an empty dashboard.
