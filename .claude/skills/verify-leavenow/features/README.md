# LeaveNow feature map

One file per user-facing feature. Each says what it is, how a user reaches it, how to drive it, and what end state proves it works.

| Feature | Surface | Journey | File |
|---|---|---|---|
| App shell, navigation and Telegram setup status | Web | `shell` | [app-shell.md](app-shell.md) |
| API health | HTTP | (curl / `Invoke-RestMethod`) | [api-health.md](api-health.md) |
| Background jobs dashboard | Web (Hangfire) | `hangfire` | [background-jobs.md](background-jobs.md) |
| Jobs page and discovery | Web | `jobs` | [jobs.md](jobs.md) |
| Job sites (login, pause, resume) | Web | `sites` | [job-sites.md](job-sites.md) |
| Job scores (rank, filter, breakdown) | Web | `scoring` | [scoring.md](scoring.md) |

## Built without a journey yet

- **Profile** (`/profile`): resume upload, Claude-parsed editable profile (milestone 1).
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1). The `jobs` journey uses the preferences and saved-search forms but doesn't check them on their own.
- **The Telegram bot itself** (milestone 4): alerts, taps and commands need a real bot and a phone, so no journey drives them. Verification runs pass an empty bot token and check that Settings says "Telegram not set up"; the bot is covered by `TelegramJobsTests` and `TelegramUpdateHandlerTests` with a fake Telegram client, and by the real run in the milestone 4 plan, Task 6.

## Not built yet

See `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10: tailored resume PDFs and applying (milestones 5-6).
