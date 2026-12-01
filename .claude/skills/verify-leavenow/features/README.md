# LeaveNow feature map

One file per user-facing feature. Each says what it is, how a user reaches it, how to drive it, and what end state proves it works.

| Feature | Surface | Journey | File |
|---|---|---|---|
| App shell and navigation | Web | `shell` | [app-shell.md](app-shell.md) |
| API health | HTTP | (curl / `Invoke-RestMethod`) | [api-health.md](api-health.md) |
| Background jobs dashboard | Web (Hangfire) | `hangfire` | [background-jobs.md](background-jobs.md) |
| Jobs page and discovery | Web | `jobs` | [jobs.md](jobs.md) |
| Job sites (login, pause, resume) | Web | `sites` | [job-sites.md](job-sites.md) |

## Built without a journey yet

- **Profile** (`/profile`): resume upload, Claude-parsed editable profile (milestone 1).
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1). The `jobs` journey uses the preferences and saved-search forms but doesn't check them on their own.

## Not built yet

See `docs/superpowers/specs/2026-11-30-leavenow-design.md` §10: the LinkedIn and JobStreet readers (milestone 2b), scores on the Jobs page (milestone 3), the Telegram bot, tailored resume PDFs and applying (milestones 4-6).
