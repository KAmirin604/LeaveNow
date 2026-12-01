using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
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

    public void Dispose() => _db.Dispose();

    // Each listing gets its own title unless a test sets one, so listings don't look like reposts of each other.
    private static JobSummary Listing(string id, string? title = null, string company = "Acme", string? salary = null) =>
        new(id, title ?? $"Backend Developer {id}", company, "Kuala Lumpur", $"https://jobs.example/{id}", salary, null);

    private static FixtureJobSite Site(JobSource source, JobSummary[][] pages) => new(source, new SiteFixture
    {
        Pages = pages.Select(page => page.ToList()).ToList(),
        Details = pages.SelectMany(page => page).ToDictionary(job => job.Url, _ => new JobDetails("Build APIs in C#.", ApplyType.InSite)),
    });

    private async Task<SavedSearch> AddSearchAsync(bool linkedIn = true, bool jobStreet = true, bool enabled = true)
    {
        await using var db = _db.Create();
        var search = new SavedSearch { Keywords = "Backend", IncludeLinkedIn = linkedIn, IncludeJobStreet = jobStreet, Enabled = enabled };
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
            db, sites, _delay, new FixedRandom(random), _clock,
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
}
