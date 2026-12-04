# Tailored resumes

When the user approves a job (GO on Telegram, or **Approve** on the Jobs page), LeaveNow writes a resume for that job from the Profile only and renders it as a PDF of 1 or 2 pages (design §4 step 5, milestone 5). Claude picks and rewords; code copies every hard fact (contact, companies, titles, dates, education, language levels) from the Profile and drops any skill the Profile lacks. A second Claude pass lists unsupported claims; one regeneration follows, and if claims remain the job becomes **Failed** with the claims as its reason. Sources: `src/LeaveNow.Core/Tailoring/`, `src/LeaveNow.Infrastructure/Tailoring/`, `src/LeaveNow.Api/Endpoints/JobEndpoints.cs`, `web/src/pages/JobsPage.tsx`.

## Sub-features

- **Approve:** `POST /api/jobs/{id}/approve` moves a Notified or Below threshold job to Approved and queues `TailoringJobs.TailorAsync(jobId)` on the Hangfire `default` queue. Any other status gets 409. The Jobs page shows an **Approve** button (accessible name `Approve <title>`) under those statuses.
- **Tailoring job:** does nothing unless the job is Approved and runs one at a time, so GO, the sweep and retries never pay twice. It retries 3 times after 1, 5 and 15 minutes. It writes `data/resumes/{jobId}.pdf` and one `TailoredResumes` row per job, replaced on each run. The end of each scan and API startup queue every Approved job.
- **Result:** Tailored, Applying, Applied, Needs manual and Failed jobs show a **Resume PDF** link (`GET /api/jobs/{id}/resume`); a Failed job also shows its reason. The **Status** filter has Tailored and Failed.
- **Render again:** `POST /api/jobs/{id}/resume/render` rebuilds the PDF of a Tailored or Needs manual job from its stored content and the current Profile without calling Claude, and overwrites the file (204). Any other status gets 409; an unknown job or one with no resume gets 404. Use it after the template or the skill groups change.
- **Telegram:** the flush sends each unsent PDF as a document with the missing skills and a Cancel button (Tailored) or the claims and a Retry button (Failed). Verification runs have no bot, so nothing is sent.
- **Hand-over:** a job that applies on the company's site (External) is never applied to by LeaveNow. Once the cancel window after the PDF has passed, the apply tick moves it to Needs manual, records a "Sent to you to apply yourself" attempt, and sends the PDF on Telegram with an I applied button. See [applying.md](applying.md).

## How to get to it (user POV)

Jobs page, a Below threshold or Notified job, **Approve**. The status moves to Tailored within seconds in a verification run, and for a company-site job on to Needs manual; **Resume PDF** opens the file.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- tailoring
```

Run it after `scoring` in the same launch: it tailors the Platform Engineer job, which `scoring` expects to find Below threshold. On a fresh launch it runs the same set-up and scan itself. Verification runs never call Claude: with `Claude:FixtureFile` set, `FixtureResumeTailor` picks the whole Profile word for word and its verifier finds no claims.

Steps: on Profile, fill the full name and, if there is no role, add Software Engineer at Initech with one bullet, then **Save profile**; on Jobs, wait for the Hooli row to be Below threshold, click **Approve Platform Engineer**, wait (up to 90 s) for Needs manual, check the row says "Apply on the company's site", click **Why?** and expect "Sent to you to apply yourself" under Applications; fetch the row's **Resume PDF** link, check it is `application/pdf`, save it as `resume.pdf` in the evidence folder and read it with PdfPig: it holds "Aisha Rahman", "Initech", "Software Engineer", "C#" and "EXPERIENCE" on 1 or 2 pages; POST `{href}/render` and expect 204 and a PDF that still holds the name; choose **Status → Needs manual** and expect only the Hooli row.

End state that proves it: `RESULT PASS`, screenshots `before-approve`, `needs-manual`, `handed-over` and `needs-manual-filter`, and `resume.pdf` in the evidence folder.

## Gotchas

- After this journey Platform Engineer is Needs manual, so a later `scoring` run in the same launch fails its "66 Below threshold" row. Run `scoring` first, or relaunch.
- The PDF uses QuestPDF's Community license, set in `AddInfrastructure`.
