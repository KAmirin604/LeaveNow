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
