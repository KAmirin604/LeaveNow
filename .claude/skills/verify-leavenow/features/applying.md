# Applying

After a job is Tailored and its cancel window has passed, LeaveNow applies to it on the browser worker, filling the form from the Profile, the Preferences, the answer bank and the tailored PDF (milestones 6a and 6b). A required field nobody knows stops the run and becomes an open question, asked on Telegram and shown in Settings. Each site starts as dry run only: the form is filled and a screenshot taken, but Submit is never clicked, until the user turns dry run off. Sources: `src/LeaveNow.Core/Applying/`, `src/LeaveNow.Infrastructure/Applying/`, `src/LeaveNow.Api/Endpoints/ApplyingEndpoints.cs`, `src/LeaveNow.Api/Endpoints/SiteEndpoints.cs`, `web/src/pages/settings/`, `web/src/pages/JobsPage.tsx`.

## Sub-features

- **Apply tick:** `ApplyJobs.TickAsync` runs every minute on the `browser` queue, and is also queued after tailoring, after an answer, after dry run is turned off and after Retry. It hands every ready company-site job to the user as Needs manual, then applies to at most one quick-apply job, the oldest, if the random gap since the last attempt has passed and today's real applications are under the daily cap.
- **Answers:** `AnswerResolver` fills a file field with the tailored PDF, keeps a prefilled value, fills contact fields from the Profile, salary, notice period and work mode from the Preferences, and anything else from the answer bank by question. A choice must match an option and a number must parse.
- **Open questions:** Settings, Answer bank, **Open questions** lists them with the job. Answering (`POST /api/questions/{id}/answer`) saves the answer to the bank with source Settings, closes every open question that asks the same thing, and queues the tick. An answered question gets 409; an answer that doesn't fit the field gets 400.
- **Dry run:** Settings, Job sites, **Dry run only: fill forms but stop before Submit** (`PUT /api/sites/{site}/dry-run`). Each site shows its latest 3 dry-run screenshots. A job gets one dry run while the site is dry run only.
- **Attempts:** the Jobs page **Why?** lists every attempt under **Applications** with its outcome and a **Screenshot** link (`GET /api/attempts/{id}/screenshot`). Statuses Applying, Applied and Needs manual have filters.
- **Sites:** LinkedIn (Easy Apply) and JobStreet fill their real forms through `ApplyFormRunner` (milestone 6b): parsers in `LinkedInApplyPages` and `JobStreetApplyPages`, browser adapters in `LinkedInApplyForm` and `JobStreetApplyForm`. The tailored PDF is uploaded as `First_Last_Resume.pdf`. A Submit whose success page never shows ends **Unconfirmed** ("Submitted, not confirmed: check the site"), the job turns Needs manual and it is never submitted again. Journeys never reach these: a verification run loads the fixture sites instead, so these paths are proven by the parser and runner tests on the captured fixtures.

## How to get to it (user POV)

Jobs page, **Approve** a quick-apply job. Settings shows any open question; answer it. Check the dry-run screenshot under Job sites, then untick dry run. The job turns Applied.

## Driving it with drive.cs

```powershell
dotnet run .claude/skills/verify-leavenow/scripts/drive.cs -- applying
```

Run it after `scoring` in the same launch: it approves the Data Analyst job, which `scoring` expects to find Below threshold. On a fresh launch it runs the same set-up and scan itself. `fixtures/sites.json` gives LinkedIn a three-step form: Full name, Email (prefilled), Expected salary, "Are you authorised to work in Malaysia?" (Yes or No), "How did you hear about this job?" (a select) and a Resume upload. The fixture site draws the filled form as a PNG with QuestPDF and logs "Fixture LinkedIn form submitted for <url>" only when it submits.

Steps: save the profile as `tailoring` does; in Settings save an expected monthly salary of 9000 and add the bank answer "Are you authorised to work in Malaysia?" = Yes; on Jobs click **Approve Data Analyst**; in Settings wait (up to 90 s) for **Open questions** to list "How did you hear about this job?" and nothing else, choose LinkedIn and **Save answer**, and expect the region gone and the answer in the bank; wait for LinkedIn's dry-run thumbnail of Data Analyst, save it as `dry-run-form.png`, and check `api.log` has no "form submitted" line; click the dry-run checkbox (it is controlled, so it changes once the API answers) and expect it unticked; on Jobs wait for Applied, open **Why?** and expect Applied, "Dry run: filled, not sent" and "Stopped at a question" under Applications, and the submit line in `api.log`.

End state that proves it: `RESULT PASS`, screenshots `bank`, `approved`, `question`, `answered`, `dry-run` and `applied`, and `dry-run-form.png` in the evidence folder.

## Gotchas

- Dry run is proven by the log line, not the checkbox: the fixture site logs a submit only when it submits.
- After this journey Data Analyst is Applied and LinkedIn is no longer dry run only. Relaunch for a clean run.
- The minimum monthly salary is a screening rule, not an answer: the form's salary field is filled from the expected monthly salary only. Without one, salary becomes an open question too.
- launch.ps1 sets the cancel window and the gap to zero. With the defaults (15 minutes, 3 to 8 minutes) the journey would time out.
