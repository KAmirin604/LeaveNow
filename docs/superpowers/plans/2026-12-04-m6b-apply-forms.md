# Milestone 6b: Filling LinkedIn and JobStreet apply forms

**Goal.** LeaveNow applies to quick-apply jobs on LinkedIn (Easy Apply) and JobStreet by itself. It fills each form step from the 6a answer sources and uploads that job's tailored PDF under a proper file name. It submits only when every required answer is known and the review page checks out. Dry runs come first, then one watched real application per site.

**Done when.**
- Dry runs on at least three real jobs per site produce screenshots in which the user finds every field right and the tailored PDF attached.
- With dry run off, one real LinkedIn application and one real JobStreet application go through while the user watches. Each ends `Applied`, with a confirmation screenshot.
- No job is ever submitted twice, and none with a wrong or missing answer.

**Inputs.**
- The 6a code: `FormStep` and field kinds, `AnswerResolver`, `ApplyScheduler`, `ApplyJobs`, `IJobSite.ApplyAsync` and `CanApply`, attempts and questions, and the dry-run switch.
- The site readers' style (`LinkedInPages`, `JobStreetPages`): pure AngleSharp parsers that use stable attributes only.
- 18 captured form steps from 2026-12-04. Their findings are summarised in the appendix. They cover two LinkedIn forms, one with 4 steps (LinkedIn's own form) and one with 6 (a Workable form), and two JobStreet forms (with 4 and 3 pages).

## Decisions

1. **Scrub better before any capture becomes a fixture.** The captures still hold personal data in places the scrubber doesn't reach:
   - signed `/ambry/` links to the user's real resume files;
   - resume file names with the name joined by underscores;
   - the phone number in national format, printed as text on the review page;
   - salaries as text;
   - a probable member ID;
   - `data-hj-masked` work history and a saved cover letter.

   The scrubber learns to clean text nodes as well as attributes, underscore- and dot-joined names, and both phone formats. It drops every `x-li-ambry-ep` value and member URN, and blanks `data-hj-masked` and `data-hj-suppress` content. Existing captures are scrubbed again. The fixture guard test from 2b gains these rules, and the user checks each new fixture before it is committed.
2. **The same shape as the site readers.** `LinkedInApplyPages` and `JobStreetApplyPages` are pure parsers. They turn a step's HTML into:
   - the step kind (question step, zero-field step, review or success);
   - its `FormStep` fields, with stable handles;
   - the buttons present;
   - any blocked state.

   Thin browser adapters do the rest:
   - read live values, since a `<select>`'s chosen option isn't in the HTML;
   - fill fields by clicking labels for custom radios and selecting native options by value;
   - upload the PDF;
   - click Next.

   All selector logic is tested on fixtures, without a browser.
3. **The loop, the same for both sites.**
   1. Read the step.
   2. Resolve every field.
   3. If a required field is unknown, close the form and ask (6a decision 2).
   4. Otherwise fill the step and press Next or Review.
   5. Repeat until the Submit step.

   Guards on the loop:
   - At most 12 steps.
   - If the step doesn't change after Next, that counts as a validation error. The attempt fails with a screenshot and a debug capture, and the form is closed unsubmitted.
   - On the review step, LeaveNow checks before Submit that the attached resume is the uploaded file. On JobStreet it also checks "You answered N out of N". A mismatch fails the attempt unsubmitted.
4. **An unconfirmed submit is never retried.** After Submit, LeaveNow looks for the success state.
   - On LinkedIn this has been seen: the dialog is gone, the Easy Apply button is gone, and the page shows "Application submitted".
   - JobStreet's success page hasn't been captured yet. Recognition starts with the URL leaving `/apply/review`, and is confirmed in Task 7.
   - If success isn't recognised, the attempt records `Unconfirmed` with a screenshot, and the job becomes `NeedsManual` with a Telegram message to check the site. It is never resubmitted automatically, because a double application is worse than a manual check.
5. **The resume is uploaded under a proper name.** The tailored PDF is uploaded as `First_Last_Resume.pdf`, built from the Profile's name, instead of `{jobId}.pdf`. LinkedIn has no file input, so the upload goes through Playwright's file-chooser event. JobStreet has a real input (`#resume-fileFile`). Both check the 2 MB limit first. On LinkedIn, each upload adds a file to the user's resume library there. That is accepted.
6. **6a answer fixes the forms need.**
   - **Exact option first.** A stored answer that equals an option word for word wins over a normalised match. That fixes ">2 Months" being picked as "2 Months".
   - **Bucketed options.** Numbers fit ranges: an expected salary of 8000 picks "RM 8K", and 4 years picks "3-5 years". If no bucket fits, the question is asked.
   - **Multi-select checkbox groups.** These become a field kind. The bank stores the chosen options as a list.
   - **Salary phrases.** "Expected monthly basic salary" is treated as expected salary. "Current salary" is answered from the bank, or asked once.
   - **Prefilled contact fields are kept.** First name, last name and phone country code keep the site's prefilled value. If they're empty, they're asked once.
7. **Fixed defaults on the review step.** LinkedIn's "Follow {Company}" is unticked. JobStreet's cover letter stays "Don't include", because its saved letter is addressed to another employer. JobStreet's "show strong interest" is left as it is.
8. **Rollout is gated by the user.** `CanApply` turns true for both sites, but dry run stays on per site, so the first runs on real jobs are dry runs. The user turns dry run off one site at a time, after checking those screenshots, and watches the first real application. The daily cap stays 10, with a 3 to 8 minute gap.

## Tasks

Tasks 1 and 2 are independent. Tasks 3 and 4 need 1 and 2, touch different files, and can run in parallel. Task 5 needs 3 and 4. Task 6 needs 5. Task 7 needs the user.

### Task 1. Scrubber and fixtures

- Add the decision 1 scrubber rules, scrub the 18 captures again, and copy them into `tests/.../Sites/Fixtures/linkedin-apply/` and `jobstreet-apply/`. The user checks each fixture before it's committed.
- **Tests.**
  - The scrubber removes an `x-li-ambry-ep` link, an underscore-joined name, a national-format phone number in text, and a `data-hj-masked` span.
  - The fixture guard rejects all four. That proves later captures can't leak these.

### Task 2. Answer fixes

- The decision 6 changes in `AnswerResolver` and `QuestionNormalizer`, plus the multi-select kind.
- **Tests.**
  - ">2 Months" stored picks ">2 Months", not "2 Months".
  - 8000 picks "RM 8K" from the JobStreet salary options, and 4 years picks the right bucket.
  - A stored list ticks exactly those checkboxes.
  - "What's your expected monthly basic salary?" resolves from the Preferences.

### Task 3. LinkedIn Easy Apply

- `LinkedInApplyPages` and the adapter, with the selectors from the appendix.
- **Tests on fixtures.**
  - Each of the 18 steps reads as the right step kind.
  - Step 1 of job 1 gives the email select, the country-code select and the prefilled mobile number, all required.
  - Job 1 step 3 gives three required text questions and two Yes/No radios with their question text.
  - The Workable form's work-experience and education steps have no fields.
  - The review step has Submit, and the follow checkbox is found.
  - The page after submit reads as success, and the open form reads as not success.

### Task 4. JobStreet apply

- `JobStreetApplyPages` and the adapter.
- **Tests on fixtures.**
  - Each step reads its kind from the URL path and the progress bar.
  - Role requirements give the selects with their question IDs and options, and the database checkbox group as a multi-select.
  - The profile step's info banner doesn't count as an error.
  - The review step reports the answered count and the attached resume's name.

### Task 5. Loop, confirmation and rollout switches

- The decision 3 loop in both adapters, plus:
  - the `Unconfirmed` outcome and its Telegram message (decision 4);
  - the upload name (decision 5);
  - the review defaults (decision 7);
  - `CanApply = true`.
- **Tests, with a fake browser session that plays fixture steps.**
  - A full LinkedIn form in dry run fills every step, stops on review without clicking Submit, and screenshots.
  - The same with dry run off clicks Submit once and ends `Applied` on the success fixture.
  - An unknown required question closes the form unsubmitted and asks.
  - A step that doesn't change after Next fails unsubmitted.
  - A review showing a different resume name fails unsubmitted.
  - A submit with no success state ends `NeedsManual` and is never retried.
  - The same set for JobStreet.

### Task 6. Full suite and journeys

- `dotnet test`, `npm run build`, `npm run lint` and all journeys pass. Journeys still never reach a real site.

### Task 7. With the user

- Restart the API. Approve or GO at least three quick-apply jobs per site and let the dry runs run. The user checks every screenshot, and every question asked is answered on Telegram.
- Capture the states still unseen, without submitting: a validation error on each site (leave a field empty and press Next), and LinkedIn's discard prompt. Each becomes a fixture, and the parser is fixed if it misreads one.
- Turn dry run off for LinkedIn. The user watches one real application through to `Applied`. Then JobStreet, whose first success page is captured and becomes a fixture.
- **Passes when** these all hold.
  - Every dry-run screenshot is right.
  - Both real applications end `Applied`, with a confirmation screenshot, and appear as applied on the site itself.
  - Nothing was submitted twice.
  - The report states the Claude cost and lists each question asked.

## Risks

- **Unseen states.** Validation errors, LinkedIn's discard prompt and JobStreet's success page have never been captured. The loop treats anything unrecognised as a failure or as unconfirmed, never as success, and Task 7 captures them.
- **LinkedIn's layout moves.** It already changed once in 2b. Field IDs change on every load, so the parsers use `componentkey`, `data-view-name` and `aria-label`. A change shows up as a failed, unsubmitted attempt with a debug capture, not as a wrong application.
- **Workable-style forms ask many sentence questions.** The first few weeks will ask often on Telegram, and the answer bank fills up.
- **The resume library on LinkedIn grows** by one file per application.
- **Account risk.** Automated applying is the most bot-like thing LeaveNow does. The cap, the gap and dry runs keep it slow and watched.

## Appendix: form findings (from the 2026-12-04 captures)

**LinkedIn Easy Apply.**
- **Opening.** Button `[data-view-name="job-apply-button"]`. It opens a native `<dialog data-testid="dialog">`. The URL stays `/jobs/view/{id}/`.
- **Step.** Content is in `[data-view-name="unified-apply"] [data-testid="lazy-column"]`. Progress text reads "k/n pages". The title is the first `<p>`; on review it's `h3` "Review your application".
- **Field handles.** Wrapper `componentkey`, either `easyApplyFieldFocus_ea.q::{id}::PHONE_MOBILE|FIRST_NAME|LAST_NAME::…` or `easyApplyFieldFocus_ea_validation_p{page}_0_{questionId}`. Input `aria-label` and `label[for]` also work. React IDs like `_r_28_` change every load.
- **Required.** A label ending in `*`. Radios have no `required` attribute.
- **Radios.** `fieldset[role=radiogroup]`, with options `div[role=radio][aria-checked]` plus `label[for]`.
- **Buttons.** Next `continue-unify`, Review `review-unify`, Submit `submit-unify` (review only), Back `back-unify`, Close `dialog button[data-dialog-dismiss]`. All of these except Close are `data-view-name` values.
- **Resume.** `#easyApplyUploadedResumeRef` is a radiogroup of earlier uploads, and the newest is checked. Upload uses `[data-view-name="upload-document-unify"]` with no file input, so it goes through the file chooser. The limit is 2 MB.
- **Review.** `[data-view-name="follow-company-unify"][aria-checked="true"]` is ticked by default.
- **Success (seen).** The dialog and the apply button are gone, and the page shows "Application status" / "Application submitted".

**JobStreet.**
- **Pages.** `/job/{id}/apply`, then `/apply/role-requirements`, `/apply/profile` (when shown) and `/apply/review`. The progress bar is `nav[aria-label="Progress bar"] [aria-current="step"]`. Each Continue is an in-page route change.
- **Questions.** Selects are `select#question-{QID}[name="questionnaire.{QID}"]`, with option values `{QID}_A_{answerId}`. Checkbox groups are `input[name="questionnaire.{QID}"]`, with the question in a preceding `<strong>`. QIDs such as `MY_Q_8094_V_4` repeat across jobs. Nothing marks a question as required, so every one is treated as required.
- **Buttons.** `continue-button`, `back-button`, and `review-submit-application` (Submit). These are `data-testid` values.
- **Resume.** `input#resume-fileFile`. Earlier resumes are radios in `fieldset#radio-resume-0`. The cover letter defaults to `coverLetter-method-none`.
- **Review.** `[data-automation="text-answered"]` reads "You answered N out of M". `span[data-testid="resume-upload"]` shows the attached file.
- **Not an error.** The profile step has a `div[role=alert]` info banner.
- **Success.** Not captured yet.
