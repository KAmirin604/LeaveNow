# App shell and navigation

The frame around every page: the **LeaveNow** header, the nav links **Jobs**, **Profile** and **Settings**, and the API status at the top right. Source: `web/src/App.tsx`.

## Sub-features

- Nav links route client-side with React Router: Jobs → `/`, Profile → `/profile`, Settings → `/settings`.
- The active link is highlighted and has `aria-current="page"`.
- The header shows `API: …` while loading, then `API: ok` when `GET /api/health` (through the Vite proxy) succeeds, or `API: offline` if it fails.

## How to get to it (user POV)

Open the web app root. The header is on every page.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- shell
```

Steps: open `/`, expect title `LeaveNow` and text `API: ok`; then for each of Profile, Settings, Jobs, click `GetByRole(AriaRole.Link, Name = <label>, Exact = true)`, expect the URL, `aria-current="page"` on that link, and a non-empty `main`.

End state that proves it: `RESULT PASS` in `journey.log`, and screenshots `01-home.png` … `04-jobs.png` each showing the matching link highlighted and `API: ok` in the header.

## Gotchas

- `API: ok` only proves the proxy reached *some* API. The journey trusts that `launch.ps1` pointed `LEAVENOW_API_URL` at this run's API; `doctor.ps1` checks the ports belong to this run.
- Page bodies are placeholders until milestone 1. The journey deliberately asserts only routing and `aria-current`, not page text, so it keeps passing when real pages land. Add page-specific journeys for their content.
