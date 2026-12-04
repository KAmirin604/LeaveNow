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
| Tailored resumes (approve, PDF, hand-over of company-site jobs) | Web | `tailoring` | [tailoring.md](tailoring.md) |
| Applying (open questions, dry run, apply) | Web | `applying` | [applying.md](applying.md) |
| Profile skill levels | Web | `shell` | [app-shell.md](app-shell.md) |

## Built without a journey yet

- **Profile resume upload** (`/profile`): Claude parses the resume and merges it into the profile (milestones 1 and 5). Covered by `ProfileEndpointsTests` and `ProfileMergeTests`; a journey would call Claude. The `shell` journey checks hand editing of a skill's level.
- **Settings** (`/settings`): preferences, saved searches, answer bank (milestone 1). The `jobs` journey uses the preferences and saved-search forms but doesn't check them on their own.
- **The Telegram bot itself** (milestones 4 to 6): alerts, taps, commands, the tailored PDF and its Cancel and Retry buttons, form questions and their answer buttons, and apply results with Retry and I applied need a real bot and a phone, so no journey drives them. Verification runs pass an empty bot token and check that Settings says "Telegram not set up"; the bot is covered by `TelegramJobsTests`, `TelegramUpdateHandlerTests`, `TailoringJobsTests` and `ApplyTelegramTests` with a fake Telegram client, and by the real runs in the milestone 4 to 6 plans.
- **Apply-form captures** (`/api/dev/captures/walk`, dev only): records real apply forms for 6b. It drives a real site, so no journey runs it.

## Not built yet

- **Applying on LinkedIn and JobStreet** (milestone 6b): both report they cannot apply yet, so their jobs wait as Tailored. Only the fixture site applies.
