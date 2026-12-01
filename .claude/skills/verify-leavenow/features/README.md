# LeaveNow feature map

One file per user-facing feature. Each says what it is, how a user reaches it, how to drive it, and what end state proves it works.

| Feature | Surface | Journey | File |
|---|---|---|---|
| App shell and navigation | Web | `shell` | [app-shell.md](app-shell.md) |
| API health | HTTP | (curl / `Invoke-RestMethod`) | [api-health.md](api-health.md) |
| Background jobs dashboard | Web (Hangfire) | `hangfire` | [background-jobs.md](background-jobs.md) |

## Not built yet

These routes exist as placeholders. Add a feature file and a journey when each lands (see `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10):

- **Profile** (`/profile`): resume upload → Claude-parsed editable profile (milestone 1).
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1).
- **Jobs** (`/`): discovered jobs with scores (milestones 2–3).
- Telegram bot, tailored resume PDFs, applying (milestones 4–6).
