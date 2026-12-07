using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Discovery;

public sealed class DiscoveryRunnerTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingDelay _delay = new();
    private readonly FakeBrowserSession _browser = new();
    private readonly RecordingJobClient _jobs = new();

    public void Dispose() => _db.Dispose();

    private static JobSummary Listing(string id, string? title = null, string company = "Acme", string? salary = null) =>
        new(id, title ?? UniqueTitle(id), company, "Kuala Lumpur", $"https://jobs.example/{id}", salary, null);

    private static string UniqueTitle(string id) => $"Backend Developer {id}";

    private static FixtureJobSite Site(JobSource source, JobSummary[][] pages) => new(source, new SiteFixture
    {
        Pages = pages.Select(page => page.ToList()).ToList(),
        Details = pages.SelectMany(page => page).ToDictionary(job => job.Url, _ => new JobDetails("Build APIs in C#.", ApplyType.InSite)),
    });

    private async Task<SavedSearch> AddSearchAsync(bool linkedIn = true, bool jobStreet = true, bool enabled = true, string keywords = "Backend")
    {
        await using var db = _db.Create();
        var search = new SavedSearch { Keywords = keywords, IncludeLinkedIn = linkedIn, IncludeJobStreet = jobStreet, Enabled = enabled };
        db.SavedSearches.Add(search);
        await db.SaveChangesAsync();
        return search;
    }

    private async Task SavePreferencesAsync(JobPreferences preferences)
    {
        await using var db = _db.Create();
        db.Preferences.Add(preferences);
        await db.SaveChangesAsync();
    }

    private async Task SeedScreenedJobAsync(JobSource source, JobSummary listing, int searchId, DateTimeOffset discoveredAt)
    {
        await using var db = _db.Create();
        var job = JobPosting.Discover(source, listing, searchId, discoveredAt);
        job.MoveTo(JobStatus.Screened);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
    }

    private async Task RunAsync(IJobSite[] sites, DiscoveryPolicy? policy = null, double random = 0.999)
    {
        await using var db = _db.Create();
        var runner = new DiscoveryRunner(
            db, sites, _browser, _jobs, _delay, new FixedRandom(random), _clock,
            MsOptions.Create(new DiscoveryOptions { Policy = policy ?? new DiscoveryPolicy() }),
            NullLogger<DiscoveryRunner>.Instance);
        await runner.RunAsync(CancellationToken.None);
    }

    private async Task<List<JobPosting>> JobsAsync()
    {
        await using var db = _db.Create();
        return await db.Jobs.AsNoTracking().OrderBy(j => j.Id).ToListAsync();
    }

    [Fact]
    public async Task Stores_new_listings_reads_each_one_and_screens_it()
    {
        var search = await AddSearchAsync();
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2", title: "Frontend Developer")]]);

        await RunAsync([site]);

        var jobs = await JobsAsync();
        Assert.Equal(["1", "2"], jobs.Select(j => j.ExternalId));
        Assert.All(jobs, job =>
        {
            Assert.Equal(JobStatus.Screened, job.Status);
            Assert.Equal("Build APIs in C#.", job.Description);
            Assert.Equal(ApplyType.InSite, job.ApplyType);
            Assert.Equal(search.Id, job.SavedSearchId);
            Assert.Equal(_clock.Now, job.DiscoveredAt);
            Assert.Equal(_clock.Now, job.DetailsFetchedAt);
        });
    }

    [Fact]
    public async Task Rejects_a_skipped_company_from_the_results_page_without_opening_the_listing()
    {
        await AddSearchAsync();
        await SavePreferencesAsync(new JobPreferences { ExcludedCompanies = ["Globex"] });
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2", company: "Globex Sdn Bhd")]]);

        await RunAsync([site]);

        var globex = (await JobsAsync()).Single(j => j.ExternalId == "2");
        Assert.Equal(JobStatus.Rejected, globex.Status);
        Assert.Equal("Excluded company: Globex", globex.RejectReason);
        Assert.Null(globex.DetailsFetchedAt);
        Assert.Equal(["https://jobs.example/1"], site.DetailsRequested);
    }

    [Fact]
    public async Task Rejects_on_the_listing_text_after_reading_it()
    {
        await AddSearchAsync();
        await SavePreferencesAsync(new JobPreferences { MaxYearsRequired = 3 });
        var listing = Listing("1");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            Pages = [[listing]],
            Details = new() { [listing.Url] = new JobDetails("At least 6 years of experience with .NET.", ApplyType.External) },
        });

        await RunAsync([site]);

        var job = Assert.Single(await JobsAsync());
        Assert.Equal(JobStatus.Rejected, job.Status);
        Assert.Equal("Asks for 6+ years (your max is 3)", job.RejectReason);
        Assert.Equal(ApplyType.External, job.ApplyType);
    }

    [Fact]
    public async Task Skips_listings_it_already_has_on_the_next_run()
    {
        await AddSearchAsync();
        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1")]])]);
        var again = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([again]);

        Assert.Single(await JobsAsync());
        Assert.Empty(again.DetailsRequested);
    }

    [Fact]
    public async Task Skips_a_repost_with_a_new_id_within_30_days()
    {
        var search = await AddSearchAsync();
        await SeedScreenedJobAsync(JobSource.LinkedIn, Listing("old", title: "Backend Developer", company: "Acme Sdn Bhd"), search.Id, _clock.Now.AddDays(-29));
        var site = Site(JobSource.JobStreet, [[Listing("new", title: "BACKEND DEVELOPER", company: "Acme (M) Sdn. Bhd.")]]);

        await RunAsync([site]);

        Assert.DoesNotContain(await JobsAsync(), j => j.ExternalId == "new");
    }

    [Fact]
    public async Task Stores_a_repost_once_the_original_is_older_than_30_days()
    {
        var search = await AddSearchAsync();
        await SeedScreenedJobAsync(JobSource.LinkedIn, Listing("old", title: "Backend Developer", company: "Acme Sdn Bhd"), search.Id, _clock.Now.AddDays(-31));
        var site = Site(JobSource.JobStreet, [[Listing("new", title: "Backend Developer", company: "Acme Sdn Bhd")]]);

        await RunAsync([site]);

        Assert.Contains(await JobsAsync(), j => j.ExternalId == "new");
    }

    [Fact]
    public async Task Reads_one_to_three_result_pages_and_stops_at_the_last_one()
    {
        await AddSearchAsync();
        JobSummary[][] fourPages = [[Listing("1")], [Listing("2")], [Listing("3")], [Listing("4")]];

        var unlucky = Site(JobSource.LinkedIn, fourPages);
        await RunAsync([unlucky], random: 0.0);
        var lucky = Site(JobSource.LinkedIn, fourPages);
        await RunAsync([lucky], random: 0.999);
        var onePage = Site(JobSource.JobStreet, [[Listing("5")]]);
        await RunAsync([onePage], random: 0.999);

        Assert.Equal([1], unlucky.PagesRequested);
        Assert.Equal([1, 2, 3], lucky.PagesRequested);
        Assert.Equal([1], onePage.PagesRequested);
    }

    [Fact]
    public async Task Stores_at_most_the_per_site_cap_of_new_listings_per_run()
    {
        await AddSearchAsync();
        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2"), Listing("3")], [Listing("4")]]);

        await RunAsync([site], new DiscoveryPolicy { MaxNewJobsPerSiteRun = 2 });

        Assert.Equal(["1", "2"], (await JobsAsync()).Select(j => j.ExternalId));
        Assert.Equal([1], site.PagesRequested);
    }

    [Fact]
    public async Task A_busy_search_leaves_the_next_search_its_share_of_the_cap()
    {
        await AddSearchAsync(keywords: "Backend");
        await AddSearchAsync(keywords: "Singapore");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            PagesByKeywords = new()
            {
                ["Backend"] = [[Listing("1"), Listing("2"), Listing("3"), Listing("4")]],
                ["Singapore"] = [[Listing("5"), Listing("6"), Listing("7")]],
            },
            Details = new[] { "1", "2", "3", "4", "5", "6", "7" }
                .ToDictionary(id => Listing(id).Url, _ => new JobDetails("Build APIs in C#.", ApplyType.InSite)),
        });

        await RunAsync([site], new DiscoveryPolicy { MaxNewJobsPerSiteRun = 4 });

        Assert.Equal(["1", "2", "5", "6"], (await JobsAsync()).Select(j => j.ExternalId));
    }

    [Fact]
    public async Task A_quiet_search_passes_its_unused_share_to_the_next()
    {
        await AddSearchAsync(keywords: "Backend");
        await AddSearchAsync(keywords: "Singapore");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            PagesByKeywords = new()
            {
                ["Backend"] = [[Listing("1")]],
                ["Singapore"] = [[Listing("5"), Listing("6"), Listing("7"), Listing("8")]],
            },
            Details = new[] { "1", "5", "6", "7", "8" }
                .ToDictionary(id => Listing(id).Url, _ => new JobDetails("Build APIs in C#.", ApplyType.InSite)),
        });

        await RunAsync([site], new DiscoveryPolicy { MaxNewJobsPerSiteRun = 4 });

        Assert.Equal(["1", "5", "6", "7"], (await JobsAsync()).Select(j => j.ExternalId));
    }

    [Fact]
    public async Task Waits_a_random_human_pause_before_every_page_load_except_the_first()
    {
        await AddSearchAsync();

        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1"), Listing("2")]])], random: 0.5);

        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)], _delay.Waits);
    }

    [Fact]
    public async Task Uses_only_enabled_searches_that_include_the_site()
    {
        var linkedInOnly = await AddSearchAsync(jobStreet: false);
        await AddSearchAsync(enabled: false);
        await AddSearchAsync(linkedIn: false);
        var site = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([site]);

        Assert.Equal([1], site.PagesRequested);
        Assert.Equal(linkedInOnly.Id, Assert.Single(await JobsAsync()).SavedSearchId);
    }

    [Fact]
    public async Task Records_when_each_site_was_scanned()
    {
        await AddSearchAsync();

        await RunAsync([Site(JobSource.JobStreet, [[Listing("1")]])]);

        await using var db = _db.Create();
        Assert.Equal(_clock.Now, (await db.SiteStates.SingleAsync(s => s.Site == JobSource.JobStreet)).LastScanAt);
        Assert.Null((await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn)).LastScanAt);
    }

    [Fact]
    public async Task Finishes_jobs_a_previous_run_left_in_discovered()
    {
        var search = await AddSearchAsync();
        await using (var db = _db.Create())
        {
            db.Jobs.Add(JobPosting.Discover(JobSource.LinkedIn, Listing("1"), search.Id, _clock.Now.AddHours(-3)));
            await db.SaveChangesAsync();
        }

        var site = Site(JobSource.LinkedIn, [[Listing("1")]]);

        await RunAsync([site]);

        var job = Assert.Single(await JobsAsync());
        Assert.Equal(JobStatus.Screened, job.Status);
        Assert.Equal(["https://jobs.example/1"], site.DetailsRequested);
    }

    [Fact]
    public async Task Queues_scoring_for_each_job_it_screens_then_for_screened_jobs_left_from_before()
    {
        var search = await AddSearchAsync();
        await SavePreferencesAsync(new JobPreferences { ExcludedCompanies = ["Globex"] });
        await SeedScreenedJobAsync(JobSource.JobStreet, Listing("backlog", title: "Data Engineer"), search.Id, _clock.Now.AddDays(-1));
        await using (var db = _db.Create())
        {
            var scored = JobPosting.Discover(JobSource.JobStreet, Listing("scored", title: "QA Engineer"), search.Id, _clock.Now.AddDays(-1));
            scored.MoveTo(JobStatus.Screened);
            scored.ApplyScoring(new ScoringDecision(JobStatus.Scored, 80));
            db.Jobs.Add(scored);
            await db.SaveChangesAsync();
        }

        var site = Site(JobSource.LinkedIn, [[Listing("1"), Listing("2"), Listing("3"), Listing("4", company: "Globex")]]);

        await RunAsync([site]);

        var ids = (await JobsAsync()).ToDictionary(j => j.ExternalId, j => j.Id);
        Assert.All(_jobs.Created, job =>
        {
            Assert.Equal(typeof(ScoringJobs), job.Type);
            Assert.Equal(nameof(ScoringJobs.ScoreAsync), job.Method.Name);
        });
        Assert.Equal([ids["1"], ids["2"], ids["3"], ids["backlog"]], _jobs.Created.Select(job => (int)job.Args[0]!));
    }

    [Fact]
    public async Task A_second_scan_queues_a_job_that_is_still_screened_again()
    {
        await AddSearchAsync();
        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1")]])]);

        await RunAsync([Site(JobSource.LinkedIn, [[Listing("1")]])]);

        var id = Assert.Single(await JobsAsync()).Id;
        Assert.Equal([id, id], _jobs.Created.Select(job => (int)job.Args[0]!));
    }

    private async Task<SiteState> StateAsync(JobSource source)
    {
        await using var db = _db.Create();
        return await db.SiteStates.AsNoTracking().SingleAsync(s => s.Site == source);
    }

    private async Task<List<string>> NoticesAsync()
    {
        await using var db = _db.Create();
        return await db.Notices.AsNoTracking().OrderBy(n => n.Id).Select(n => n.Text).ToListAsync();
    }

    [Fact]
    public async Task A_captcha_pauses_the_site_for_24_hours_and_stops_scanning_it()
    {
        await AddSearchAsync();
        await AddSearchAsync();
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { SearchProblem = SiteProblem.Captcha });

        await RunAsync([site]);

        Assert.Equal([1], site.PagesRequested);
        Assert.Equal(["LinkedIn-search"], _browser.DebugCaptures);
        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(SitePauseReason.Captcha, state.PauseReason);
        Assert.Equal(_clock.Now.AddHours(24), state.PausedUntil);
        Assert.StartsWith("LinkedIn is paused. It showed a CAPTCHA", Assert.Single(await NoticesAsync()));
    }

    [Fact]
    public async Task The_login_page_pauses_the_site_until_the_user_resumes_it()
    {
        await AddSearchAsync();

        await RunAsync([new FixtureJobSite(JobSource.JobStreet, new SiteFixture { SearchProblem = SiteProblem.LoggedOut })]);

        var state = await StateAsync(JobSource.JobStreet);
        Assert.Equal(SitePauseReason.LoggedOut, state.PauseReason);
        Assert.Null(state.PausedUntil);
    }

    [Fact]
    public async Task Three_failed_page_loads_in_a_row_pause_the_site()
    {
        await AddSearchAsync();
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[Listing("1"), Listing("2"), Listing("3"), Listing("4")]] });

        await RunAsync([site]);

        var jobs = await JobsAsync();
        Assert.Equal(["1", "2", "3"], jobs.Select(j => j.ExternalId));
        Assert.All(jobs, job => Assert.Equal(JobStatus.Discovered, job.Status));
        Assert.Equal(3, site.DetailsRequested.Count);
        Assert.Equal(["LinkedIn-details", "LinkedIn-details", "LinkedIn-details"], _browser.DebugCaptures);
        Assert.Equal(SitePauseReason.RepeatedFailures, (await StateAsync(JobSource.LinkedIn)).PauseReason);
        Assert.StartsWith("LinkedIn is paused. Its pages kept failing", Assert.Single(await NoticesAsync()));
    }

    [Fact]
    public async Task A_paused_site_is_skipped_while_the_other_site_still_runs()
    {
        await AddSearchAsync();
        await using (var db = _db.Create())
        {
            var linkedInState = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
            linkedInState.RecordProblem(SiteProblem.Captcha, "Unusual activity", _clock.Now, new DiscoveryPolicy());
            await db.SaveChangesAsync();
        }

        var linkedIn = Site(JobSource.LinkedIn, [[Listing("1")]]);
        var jobStreet = Site(JobSource.JobStreet, [[Listing("2", title: "Data Engineer")]]);

        await RunAsync([linkedIn, jobStreet]);

        Assert.Empty(linkedIn.PagesRequested);
        Assert.Equal(["2"], (await JobsAsync()).Select(j => j.ExternalId));
    }

    [Fact]
    public async Task A_good_page_load_resets_the_failure_count()
    {
        await AddSearchAsync();
        var good = Listing("2", title: "Frontend Developer");
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture
        {
            Pages = [[Listing("1"), good]],
            Details = new() { [good.Url] = new JobDetails("Build UIs.", ApplyType.InSite) },
        });

        await RunAsync([site]);

        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(0, state.ConsecutiveFailures);
        Assert.Null(state.LastError);
        Assert.Null(state.PauseReason);
    }

    [Fact]
    public async Task An_unexpected_error_counts_as_a_failed_page_load()
    {
        await AddSearchAsync();

        await RunAsync([new BrokenJobSite()]);

        var state = await StateAsync(JobSource.LinkedIn);
        Assert.Equal(1, state.ConsecutiveFailures);
        Assert.Equal("PageFailed: Timeout 30000ms exceeded.", state.LastError);
        Assert.Null(state.PauseReason);
    }

    private sealed class BrokenJobSite : IJobSite
    {
        public JobSource Source => JobSource.LinkedIn;

        public Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken) =>
            throw new TimeoutException("Timeout 30000ms exceeded.");

        public Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken) =>
            throw new TimeoutException("Timeout 30000ms exceeded.");

        public bool CanApply => false;

        public Task<LeaveNow.Core.Applying.ApplyResult> ApplyAsync(
            JobPosting job, LeaveNow.Core.Applying.ResumeFile resume, LeaveNow.Core.Applying.AnswerResolver answers, bool dryRun,
            Func<CancellationToken, Task> recordSubmitBeforePressing, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
