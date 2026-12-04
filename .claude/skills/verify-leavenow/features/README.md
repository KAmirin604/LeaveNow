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
| Tailored resumes (approve, PDF) | Web | `tailoring` | [tailoring.md](tailoring.md) |
| Profile skill levels | Web | `shell` | [app-shell.md](app-shell.md) |

## Built without a journey yet

- **Profile resume upload** (`/profile`): Claude parses the resume and merges it into the profile (milestones 1 and 5). Covered by `ProfileEndpointsTests` and `ProfileMergeTests`; a journey would call Claude. The `shell` journey checks hand editing of a skill's level.
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1). The `jobs` journey uses the preferences and saved-search forms but doesn't check them on their own.
- **The Telegram bot itself** (milestones 4 and 5): alerts, taps, commands, the tailored PDF and its Cancel and Retry buttons need a real bot and a phone, so no journey drives them. Verification runs pass an empty bot token and check that Settings says "Telegram not set up"; the bot is covered by `TelegramJobsTests`, `TelegramUpdateHandlerTests` and `TailoringJobsTests` with a fake Telegram client, and by the real runs in the milestone 4 and 5 plans.

## Not built yet

See `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10: applying (milestone 6).
