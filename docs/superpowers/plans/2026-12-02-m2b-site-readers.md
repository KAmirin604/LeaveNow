# Milestone 2b: LinkedIn and JobStreet readers

**Goal.** Scan now reads real LinkedIn and JobStreet Malaysia results for each saved search. It stores real listings, and the Jobs page shows them with their screening results. M2a built everything around the `IJobSite` seam. This milestone adds the two real implementations and nothing else.

**Done when.** A real scan with the user's saved search puts real LinkedIn and JobStreet jobs on the Jobs page. Rejected rows show their reasons, and both sites stay `Active`.

**Inputs.** Spec §3, §4 step 1, §7 and §8. The M2a plan (`2026-12-01-m2a-discovery-foundation.md`). Selector findings and a working AngleSharp prototype from 2026-12-02, built against `src/LeaveNow.Api/data/captures/scrubbed/`. The prototype was rerun today against all 13 scrubbed captures and parses every one: 30 JobStreet cards, 25 LinkedIn cards per page, and all 9 job pages. Nothing here reads `captures/raw/`.

## Decisions

1. **Each site is a pure page parser plus a thin adapter.** `LinkedInPages` and `JobStreetPages` turn HTML, the final URL and the current time into `SearchPage` or `JobDetails`, or throw `SiteProblemException`. `LinkedInSite` and `JobStreetSite` build the URL, load the page through the browser session and call the parser. All selector logic is then testable on saved HTML with no browser. This is the shape the prototype already has.
2. **Parse with AngleSharp 1.11.0.** This is the one new package. Versions below 1.5.0 carry advisory GHSA-pgww-w46g-26qg, and 1.11.0 has no dependencies on net10.0. Playwright locators were rejected because every parser test would need Chrome, and the parsers would be bound to a live page.
3. **Page loading moves into the browser session.** `IBrowserSession` gains one method that opens a URL, waits for DOMContentLoaded plus a settle time, and returns the HTML and the final URL after redirects. `CaptureJobs` switches to it in the same task. Its settle setting moves from `CaptureOptions` to `BrowserOptions`, and the old setting is deleted everywhere it is set.
4. **Login and CAPTCHA checks use the final URL and the page.** The rules come from findings §6. LinkedIn treats a missing logged-in marker as logged out and a present marker as a layout change. Most of these rules are unverified because no blocked page was captured. They fail toward `PageFailed`, which M2a already pauses after three in a row. A missed login page therefore costs at most three page loads.
5. **No external-apply URL in this milestone.** `JobPosting` has no such column, so storing it would mean a migration for data nothing reads until milestone 6. The parser still reports `ApplyType.External`. Milestone 6 can reread the page when it needs the link.
6. **LinkedIn search URL assumptions stay assumptions.** The plan uses `location=Malaysia` when the saved search has no location, and `start=(page-1)*25` for paging. Only the real scan in Task 6 can prove them. If `start` is ignored, page 2 repeats page 1 and the existing dedupe absorbs it.
7. **Real sites register only when `Discovery:FixtureFile` is unset.** They are scoped, like the browser session they use. Verification journeys keep using the fixture sites, so automated runs never reach LinkedIn or JobStreet.
8. **Test fixtures are six scrubbed captures**, the ones listed in findings §10. The user checks each one for their name, email and phone before it is committed.

## Tasks

Tasks 1 and 2 are independent. Tasks 3 and 4 both need Task 2 and touch different files, so they can run in parallel. Task 5 needs 3 and 4. Task 6 needs the user at the PC.

### Task 1. Add the test fixtures

- Copy the six scrubbed files into `tests/LeaveNow.Infrastructure.Tests/Sites/Fixtures/linkedin/` and `.../jobstreet/`, and copy them to the test output.
- The user opens each one and searches for their full name, first name, email and phone. Commit only after they confirm.
- **Test.** A fixture guard test checks every fixture for email addresses, phone-number patterns and executable `<script>` tags. JSON and `ld+json` data scripts are allowed. It proves that a later capture added as a fixture cannot leak contact details or carry live script. The user's name check stays manual, because putting the name in a test would commit it.

### Task 2. Shared parsing pieces

- Add AngleSharp 1.11.0 to Infrastructure.
- Port `HtmlText` (text with line breaks at block elements), `PostedAge` (relative age to a date) and `SitePages` (CAPTCHA signs, the on-site URL check, the problem exceptions) from the prototype.
- **Tests.** `PostedAge` covers `Posted 3 weeks ago3 weeks ago`, `53m ago` (minutes on JobStreet), `6h ago•Viewed`, `1d ago` and text with no age (null). These prove that both sites' real date strings become the right `PostedAt`, including LinkedIn's doubled text. `SitePages` covers a Cloudflare iframe and a "Just a moment" title as CAPTCHA, and all six fixtures as not CAPTCHA. That proves the rules fire on bot checks and stay quiet on the real pages. `HtmlText` covers a nested list inside a paragraph. It proves descriptions keep their line structure.

### Task 3. JobStreet parser

- Port `JobStreetPages` with the search URL, card parsing, next-page detection, job page parsing and the blocked-page checks.
- **Tests on the fixtures.**
  - The results page gives 30 jobs. The first is `96218493`, `Developer Programmer`, `Sin Thye Management Sdn Bhd`, with its salary, location and age. The last is `96195947`, and `HasNextPage` is true. This proves every card field is read from the real layout.
  - A card with no salary gives null salary. That proves screening never sees a made-up salary.
  - The two job pages give the expected description start and end, `InSite`, and salary present or absent. This proves descriptions and apply type come out whole.
  - The search URL for `C# developer` in `Kuala Lumpur`, page 2, equals the expected `AbsoluteUri`, and a blank location gives `in-Malaysia`. This proves scans hit the address format JobStreet actually serves.
  - A results page with no cards and a `0 jobs` counter gives an empty page, not an error. A page without the job page root throws `PageFailed`. This proves an empty search is not counted as a site failure, and a changed layout is.

### Task 4. LinkedIn parser

- Port `LinkedInPages` with the same parts, plus the `/safety/go/` decoding that tells `External` from Easy Apply.
- **Tests on the fixtures.**
  - The results page gives 25 jobs. Card 1 is `4361232312`, `Fullstack Developer`, `pitchIN`, `Kuala Lumpur (Hybrid)`, with URL `https://www.linkedin.com/jobs/view/4361232312/`. Card 18 keeps the `|` in its title. This proves IDs, titles and URLs come out right although cards have no links.
  - The detail panel that LinkedIn embeds in the results page adds no extra job. This proves the selected job is not counted twice.
  - The Easy Apply page gives `InSite`, and the external page gives `External`, each with the expected description start and end. This proves apply type is right for both kinds.
  - A final URL on `/authwall` or `/login` throws `LoggedOut`. A results page with the logged-in marker but no cards and no "No matching jobs" text throws `PageFailed`. This proves a logout pauses the site until the user logs in, instead of counting as three failures.
  - The search URL test checks `keywords`, `location` and `start` for pages 1 and 2.

### Task 5. Adapters, page loading and registration

- Add the page-load method to `IBrowserSession` and switch `CaptureJobs` to it (decision 3).
- Add `LinkedInSite` and `JobStreetSite`. Each refuses a detail URL that is not https on its own domain before loading anything.
- Register both in `DependencyInjection` when no fixture file is set (decision 7).
- **Tests.**
  - Resolving `IEnumerable<IJobSite>` with no fixture file gives exactly LinkedIn and JobStreet. With a fixture file it gives only the fixture sites. This proves a real app scans the real sites and a verification run never does.
  - `GetDetailsAsync` with an `http://` or other-domain URL throws `PageFailed` and the fake session records no page load. This proves a bad stored URL never sends the browser off-site.
  - The existing `BrowserSessionTests` gains a case that loads a local file through the new method and gets its HTML and final URL back in headless Chrome. This proves the shared load path works on a real browser.
  - The capture tests still pass. This proves `CaptureJobs` behaves the same after the move.
- Update `README.md`. The status line says milestone 2b is done, and the lines saying a scan finds nothing are removed.

### Task 6. Real scan with the user's saved search

This needs the user at the PC, because a visible Chrome window opens on the real sites with their logged-in profile.

- Run `dotnet test LeaveNow.slnx`, `npm run build` and `npm run lint`, and all four verify journeys. Everything passes.
- Start the API and web app without a fixture file. Check that both sites show `Active` in Settings, and log in again if either is logged out.
- Click **Scan now**, wait for the scan to finish, and screenshot the Jobs page.
- **Passes when** these all hold.
  - The Jobs page lists at least one LinkedIn and one JobStreet job from this scan, with real titles and companies.
  - Every Rejected row shows a reason. If nothing was rejected, the report says so rather than claiming the reasons work.
  - LinkedIn job locations are in Malaysia. That checks decision 6's `location` assumption.
  - The log shows page 2 of LinkedIn adding new IDs, or the report says page 2 repeated page 1. That checks the `start` assumption.
  - Both sites are still `Active`, and `data/debug/` has no new captures.
- If a page fails, its debug capture is scrubbed through the capture tool and becomes a new fixture test (spec §8), and the parser is fixed before the milestone counts as done.

## Risks

- **Unverified blocked-page rules.** A real CAPTCHA or login wall could look different from what decision 4 expects. The worst case is three failed loads and a pause, which M2a already handles.
- **LinkedIn IDs live in `componentkey`**, an attribute LinkedIn can rename at any time. A rename shows up as `PageFailed` with a debug capture, not as wrong data.
- **One scan proves one day's layout.** Both sites change markup without notice. The debug-capture-to-fixture loop is the recovery path.
