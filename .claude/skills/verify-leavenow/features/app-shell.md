# App shell and navigation

The frame around every page: the **LeaveNow** header, the nav links **Jobs**, **Profile** and **Settings**, and the API status at the top right. Source: `web/src/App.tsx`.

## Sub-features

- Settings has a **Telegram** section: "Telegram not set up" without a bot token, "Waiting for /start" with a token but no chat ID, "Connected to @<bot>" with both (`GET /api/telegram`). A verification run has no token, so the journey checks the first.
- Nav links route client-side with React Router: Jobs → `/`, Profile → `/profile`, Settings → `/settings`.
- The active link is highlighted and has `aria-current="page"`.
- The header shows `API: …` while loading, then `API: ok` when `GET /api/health` (through the Vite proxy) succeeds, or `API: offline` if it fails.

## How to get to it (user POV)

Open the web app root. The header is on every page.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- shell
```

Steps: open `/`, expect title `LeaveNow` and text `API: ok`; then for each of Profile, Settings, Jobs, click `GetByRole(AriaRole.Link, Name = <label>, Exact = true)`, expect the URL, `aria-current="page"` on that link, and a non-empty `main`; then click Settings and expect the Telegram region to contain `Telegram not set up`; then on Profile fill the full name, add the skill C# if it isn't there, set its level (Strong, or Expert when it is already Strong), 6 years and the group Backend, click **Save profile**, reload, and expect the C# row in the Skills group to keep that level, 6 years and Backend.

End state that proves it: `RESULT PASS` in `journey.log`, and screenshots `01-home.png` … `04-jobs.png` each showing the matching link highlighted and `API: ok` in the header, `05-telegram.png` with the Telegram section, and `profile-saved` and `profile-reloaded` showing the C# skill's level and group.

## Gotchas

- `API: ok` only proves the proxy reached *some* API. The journey trusts that `launch.ps1` pointed `LEAVENOW_API_URL` at this run's API; `doctor.ps1` checks the ports belong to this run.
- Page bodies are placeholders until milestone 1. The journey deliberately asserts only routing and `aria-current`, not page text, so it keeps passing when real pages land. Add page-specific journeys for their content.
