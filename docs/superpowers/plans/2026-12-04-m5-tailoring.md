# Milestone 5: Tailoring

**Goal.** When the user taps GO, LeaveNow writes a resume for that job and sends the PDF to Telegram. The resume rewords, reorders and selects facts from the user's Profile, and never adds a fact that isn't there. Because the Profile is the only source of facts, this milestone first makes the Profile richer, and makes a re-upload add to it instead of wiping manual edits. The user chose this on 2026-12-04.

**Done when.** The user's Profile holds the new fields, and re-uploading the resume keeps their manual edits. Tapping GO on a real job brings a 1 to 2 page PDF to Telegram within a few minutes, with the job's missing skills listed beside it and a Cancel button. The user reads two tailored resumes and finds no invented fact, and agrees each one fits its job. The Tokio Marine job, approved in milestone 4, is tailored too.

**Inputs.**
- **Spec.** §3 (`IResumeTailor`, `IResumeRenderer`), §4 step 5 and the Cancel and Retry transitions, §5 (`Profile`, `TailoredResume`, `data/resumes/{jobId}.pdf`), §6 (the tailored PDF and Failed messages), §7 (unsupported claims), and §8 (PDF tests).
- **Profile code.** `ProfileData` (contact, summary, skills as strings, roles, education, projects, certifications, achievements), stored as one jsonb column. `ClaudeResumeParser` with `ResumePrompts`. The profile endpoints, whose upload replaces the whole profile.
- **Pipeline code.** `IClaudeJsonClient` and the scoring pattern, `JobScore` (top matches and missing skills), `TelegramNotifier`, `TelegramUpdateHandler` (GO currently stops at `Approved`), and `StorageOptions.DataDirectory`.
- **Packages.** QuestPDF 2026.9.2 and PdfPig 0.1.16 are already referenced.

## Decisions

1. **The richer Profile, in the domain's own shape.**
   - A skill becomes `{name, years?, level?}`, with level one of Familiar, Working, Strong or Expert. A JSON converter still reads the old plain-string skills, so stored profiles load without a data migration.
   - New `languages` (`{language, level}`), a `url` on each project, and `otherFacts`, which is free text for anything true that fits nowhere else.
   - Awards, talks and open source go in the existing `achievements`.
   - The parser schema gains the new fields and fills them only when the resume states them. Scoring prompts read skill years and levels when they are present.
2. **Re-upload merges and never deletes.** `ProfileMerge.Merge(current, parsed)` is pure Core code.
   - A field that is empty in the current profile takes the parsed value. Anything the user already filled in stays.
   - Roles match on company plus title, ignoring case and spacing. A matched role keeps its fields and gains only bullets it doesn't already have. An unmatched role is added.
   - Skills, projects, education, certifications, achievements and languages are unions, matched by normalised name.
   - The upload dialog no longer warns about replacement. The page shows what the merge added.
3. **Claude picks and rewords. Code copies the facts.** The tailoring reply holds:
   - a summary;
   - an ordered list of chosen skill names;
   - for each chosen role, its index in the profile plus reworded bullets, each naming the profile bullet indices it rests on;
   - chosen project indices with reworded descriptions;
   - chosen certification and achievement indices.

   Contact details, company names, job titles, dates, education, and language levels are copied from the Profile by code, never written by Claude. A skill name that isn't in the Profile is dropped by code. So the only text that can carry an invented claim is the summary, the reworded bullets and the project descriptions.
4. **A second Claude pass checks that text.** The verifier gets each reworded line with the profile facts it cites, and returns the claims they don't support. Any claim means one regeneration, with the claims named in the prompt. If the second try still has claims, the job becomes `Failed` with the reason. Telegram then gets the PDF with the claims listed and a Retry button (spec §7). Both passes use the writing model (Sonnet). The job ad goes inside tags and is treated as data, as in scoring.
5. **Statuses.** The status table gains these moves:
   - `Approved → Tailored | Failed`;
   - `Tailored → Declined`, for Cancel before applying starts;
   - `Failed → Approved`, for Retry on a tailoring failure;
   - `BelowThreshold → Approved` and `Notified → Approved` from the dashboard (spec §4).

   `JobPosting` gains `FailReason`. A `TailoredResume` row (job 1:1, content JSON, PDF path, verified flag, unsupported claims) is replaced on each run, not versioned (spec §5). This is one migration.
6. **Tailoring is a Hangfire job on `default`, and it converges.** GO and the dashboard's Approve button enqueue `TailorAsync(jobId)`, with the same retries as scoring. It does nothing unless the job is `Approved`. The end of each scan, and API startup, enqueue every `Approved` job. That also picks up the Tokio Marine job from milestone 4.
7. **The PDF is one fixed template laid out like the user's own resume.** It is a compact single column, built with QuestPDF's Community license, which is free for an individual. It has no images, tables or colour blocks, so job-site parsers read it cleanly.
   - **Font.** Liberation Serif, a Times-compatible font under the SIL Open Font License, is embedded in the Infrastructure assembly. The PDF looks the same whatever fonts the machine has.
   - **Header.** The name is bold and centred. The address goes on the line below, then "phone – email". The LinkedIn URL isn't printed.
   - **Sections.** Headings are bold, underlined capitals, in this order: SUMMARY, WORK EXPERIENCE, PROTOTYPES & HACKATHONS (projects), EDUCATION, SKILLS, OTHER. Empty sections are left out.
   - **Entries.** Each role, project and school has its company, project title or institution in bold on its own line. Below it is an italic line with the title, placement or qualification on the left and the dates on the right, then "•" bullets with a hanging indent. Dates read like "March 2024 – Present", or a bare year when only the year is known. A project name such as "Impact Hack (Top 10 Finalist, 2023)" splits into the title, the placement and the year. Education details become one bullet per ";".
   - **Skills.** Profile skills carry an optional group. The parser fills it from labels like "Backend:", and the Profile form edits it. Each group is one bullet, "**Backend:** C#, .NET", in the profile's group order with tailoring's order inside the group. Ungrouped skills follow in one bullet, then "**Languages:**" from the profile's languages.
   - **Other.** Certifications and achievements are bullets. An achievement that only repeats a project on the resume is left out, matched by normalised name, and the tailoring prompt asks Claude not to pick one. Other facts aren't printed.
   - **Length.** It aims for one page. It is saved to `data/resumes/{jobId}.pdf`. A content check keeps it to two pages. If a third page starts, the renderer drops the oldest roles' extra bullets first and tries again.
   - **Render again.** `POST /api/jobs/{id}/resume/render` rebuilds a Tailored job's PDF from its stored `TailoredResume` content and the current profile, without calling Claude, and overwrites the file. It is for after the template or the skill groups change. An unknown job or one with no resume gets 404. A job that isn't Tailored, or whose stored content no longer fits the profile, gets 409.
8. **Telegram.**
   - The PDF is sent as a document, with the job title, the missing skills from the full score (spec: reported, never added) and a Cancel button.
   - Cancel works only while the job is `Tailored`, so it moves the job to `Declined`.
   - Retry on a failure message works only while the job is `Failed`, so it moves the job back to `Approved` and enqueues tailoring.
   - The caption says applying comes in milestone 6.
   - Callback data gains `cancel:{id}` and `retry:{id}`. These messages go through the same flush and outbox as alerts. A `Tailored` job whose PDF wasn't sent is the queue.
9. **Verification runs never call Claude.** A `FixtureResumeTailor` returns recorded content when `Claude:FixtureFile` is set, like the fixture scorer. Automated tests use the fake `IClaudeJsonClient`.

## Tasks

Task 1 comes first. Task 2 needs it. Tasks 3 and 4 both need 2 and touch different files, so they can run in parallel. Task 5 needs 3 and 4. Task 6 needs 5. Task 7 needs the user at the PC.

### Task 1. Richer Profile and merge on re-upload

- Core: the skill, language, project-URL and other-facts fields, the old-skills JSON reader, and `ProfileMerge`.
- Infrastructure: the parser schema and prompt, and scoring prompts that read skill years and levels.
- Api and web: upload merges instead of replacing. The Profile form edits the new fields, and the page shows what a merge added.
- **Tests.**
  - A stored profile with plain-string skills loads with those names and no years or level. That proves today's profile survives the change.
  - Merging a parsed resume into an edited profile keeps every edited value, adds a new role, adds a new bullet to a matched role and adds no duplicate skill. That proves a re-upload can't wipe manual edits.
  - The parser schema test still matches `ProfileData`'s JSON. A recorded reply with languages and skill years parses into them.
  - The upload API test posts a resume onto an edited profile and gets the merged profile back.
  - `npm run build` and `npm run lint` pass.

### Task 2. Tailoring types, statuses and migration

- Core: `TailoredContent` (decision 3), `TailoredResumeBuilder`, which assembles the final resume from the content plus the Profile, `IResumeTailor`, `IResumeRenderer`, the status moves, and `FailReason`.
- Infrastructure: the `TailoredResume` entity and the migration.
- **Tests.**
  - The builder copies the contact details, companies, titles, dates and education from the Profile whatever the content says. It drops a skill not in the Profile, and refuses a role index or a bullet citation that is out of range. That proves Claude can't change a hard fact or add a skill.
  - The new moves are allowed, and `Rejected → Approved` and `Applied → Declined` are not.
  - The migration test round-trips a `TailoredResume` and a `FailReason`.

### Task 3. Claude tailor and verifier

- `ClaudeResumeTailor : IResumeTailor` builds the tailoring and verification requests from the Profile, the job and its full score, and reads the replies.
- **Tests with the fake client.**
  - Both requests use the writing model. The job description is inside its tags, and the tailoring request carries the missing skills, marked as not to be added.
  - A recorded reply becomes `TailoredContent` with the right indices and citations.
  - A verifier reply with no claims returns none. One with claims returns them.
  - One malformed reply followed by a good one succeeds. Two malformed replies throw.

### Task 4. PDF renderer

- `QuestPdfResumeRenderer : IResumeRenderer` renders the template from decision 7.
- **Tests with PdfPig.**
  - A rendered resume reads back with the name, every chosen role's company and title, and every skill, in section order. That proves what the user approved is what an employer's parser reads.
  - A typical profile is 1 page. A profile with ten long roles still comes out at two pages, with the newest roles whole.
  - Empty sections leave no heading behind.
  - Headings are the capital ones in decision 7's order, dates read "March 2021 – Present", each skill group is one "Backend: C#, .NET" line, and an achievement that repeats a shown project isn't printed.
- **API test.** `POST /api/jobs/{id}/resume/render` rewrites a Tailored job's PDF with the current profile's skill groups and queues no tailoring. A job that isn't Tailored gets 409 and an unknown job 404.

### Task 5. Tailoring job and Telegram

- `TailoringJobs.TailorAsync(jobId)` runs tailor, verify, regenerate once, then render. It saves the `TailoredResume` and PDF and moves the job to `Tailored` or `Failed`.
- GO and Approve enqueue it. Scans and startup sweep `Approved` jobs.
- `TelegramNotifier` sends the PDF and failure messages. `TelegramUpdateHandler` answers Cancel and Retry.
- **Tests with fakes and a real database.**
  - A job with clean content ends `Tailored`, with a PDF on disk and one Telegram document carrying the missing skills and a Cancel button.
  - Claims on the first try and none on the second end `Tailored` after two tailoring calls. Claims on both tries end `Failed`, with the claims in `FailReason` and a Retry message.
  - Running `TailorAsync` twice tailors once. That proves GO, the sweep and retries don't pay twice.
  - Cancel on a `Tailored` job gives `Declined`, and a second Cancel changes nothing. Retry on a `Failed` job gives `Approved` and enqueues tailoring.
  - The GO tap enqueues tailoring through the recording Hangfire client.

### Task 6. Dashboard, fixture tailor and journeys

- Jobs page:
  - an Approve button on `Notified` and `BelowThreshold` jobs;
  - the tailored PDF linked from a job's details;
  - the fail reason shown on `Failed` jobs;
  - `Tailored` and `Failed` added to the filter.
- `GET /api/jobs/{id}/resume` serves the PDF.
- `FixtureResumeTailor` and its fixture are registered when `Claude:FixtureFile` is set.
- **Tests.**
  - An API test approves a `BelowThreshold` job and gets the PDF back after tailoring.
  - A new `tailoring` verify journey approves a fixture job, waits for `Tailored` and downloads a PDF that PdfPig reads.
  - The `profile` checks in the `shell` journey edit a skill level, and the change survives a reload.
  - The full suite, `npm run build`, `npm run lint` and all journeys pass.

### Task 7. Real run with the user

- The user fills the new Profile fields, then re-uploads their resume to see the merge keep their edits.
- The startup sweep tailors the Tokio Marine job. The user then taps GO on one more real alert.
- **Passes when** these all hold.
  - Both PDFs arrive on Telegram with missing skills and a Cancel button, at 1 or 2 pages each.
  - The user reads both and finds no fact that isn't in their Profile, and agrees each fits its job. Any invented fact is a failed run. It is fixed in the prompt or builder before the milestone counts.
  - Cancel on one gives `Declined` on the Jobs page.
  - If verification failed and regenerated, the report says so, with the claims it caught.
  - The report states the Claude cost of these runs from the Anthropic console.

## Risks

- **Rewording can still mislead without a new fact.** "Led" for "helped with", say. The verifier is told to flag changes of degree as unsupported, but it is a model judging a model. The user's read in Task 7 is the real check.
- **The two-page cut drops content.** It removes the oldest roles' extra bullets first, so recent work stays whole. A user with long project lists may want a say in that order later.
- **Merge matching is by name.** A role whose title changed between resumes ("Developer" to "Software Developer") is added as a second role. The user deletes the duplicate on the Profile page, and nothing else is lost.
- **QuestPDF licence.** The Community license covers personal use. That fits a one-user local app.
