# Job scores

Every job that passes screening is scored by Claude from 0 to 100 (design §4 step 3). A quick score with the screening model (Haiku) stops clear misfits below `Pipeline:ScreeningCutoff` (50) as **Below threshold**. The rest get a full score with the writing model (Sonnet): four parts (skills, seniority, domain, location and salary), the top three matches and the missing skills. LeaveNow computes the total as a weighted average (40/25/15/20, `ScoreWeights.Default`); at `Pipeline:ScoreThreshold` (70) or more the job is **Scored**, otherwise **Below threshold**. Sources: `src/LeaveNow.Core/Scoring/`, `src/LeaveNow.Infrastructure/Scoring/`, `src/LeaveNow.Api/Endpoints/JobEndpoints.cs`, `web/src/pages/JobsPage.tsx`.

## Sub-features

- **Scoring job:** a scan queues `ScoringJobs.ScoreAsync(jobId)` on the Hangfire `default` queue for each job it screens, then for every other job still Screened. It retries 3 times after 1, 5 and 15 minutes. It does nothing unless the job is Screened and reuses a stored quick score, so a rerun never pays twice. Each score is a `JobScores` row (one Quick, at most one Full per job); `Jobs.Score` holds the score that decided the status.
- **List:** `GET /api/jobs` returns each job's `score`. The page has a **Score** column, sorts by score by default (**Sort by → Newest** for discovery order), and the **Status** filter has Scored and Below threshold.
- **Breakdown:** `GET /api/jobs/{id}` returns `quickScore` and `fullScore` (total, breakdown, top matches, missing skills, model). **Why?** next to a score opens it in place under the row; a job stopped by its quick score says so.

## How to get to it (user POV)

Open the app; Jobs is the home page. Scores appear within seconds of a scan finding a job.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- scoring
```

Run it after `jobs` in the same launch (it reuses that scan; on a fresh launch it runs the same set-up and scan itself). Verification runs never call Claude: `launch.ps1` sets `Claude:FixtureFile` to `fixtures/scores.json`, which scores by job title.

Steps: wait (up to 90 s) until the first three rows are, in order, Backend Developer `83` Scored, Platform Engineer `66` Below threshold and Data Analyst `30` Below threshold, followed by the two rejected jobs without a score; choose **Status → Scored** and expect only the Acme row; click **Why?** and expect the region "Score breakdown for Backend Developer" with Skills 90, Location and salary 80, the three top matches and Kubernetes missing; choose **Status → Below threshold**, click **Why?** on the Umbrella row and expect "Quick score 30".

Expected totals, worked by hand from `fixtures/scores.json`: Backend 0.40·90 + 0.25·80 + 0.15·70 + 0.20·80 = 82.5 → 83; Platform 0.40·70 + 0.25·60 + 0.15·60 + 0.20·70 = 66; Data Analyst stops at its quick score 30.

End state that proves it: `RESULT PASS` and screenshots `ranked`, `scored`, `breakdown` and `quick-only`. Side effect check:

```powershell
docker compose exec -T postgres psql -U leavenow -d <database from run.json> -c 'SELECT j."Title", j."Status", j."Score", s."Stage", s."Score", s."Model" FROM "Jobs" j JOIN "JobScores" s ON s."JobPostingId" = j."Id" ORDER BY j."Id", s."Stage"'
```

shows Backend Developer with a Quick 85 and a Full 83 row, Platform Engineer with Quick 75 and Full 66, and Data Analyst with only Quick 30, all with model `fixture`.

## Gotchas

- A title missing from `fixtures/scores.json` makes its scoring job fail; the job stays Screened while Hangfire retries (1, 5 and 15 minutes) and then shows as failed in the dashboard. Add a score for every fixture title that passes screening.
- The list shows at most 200 jobs, newest first, before sorting by score, so a very old high score can fall off the page.
