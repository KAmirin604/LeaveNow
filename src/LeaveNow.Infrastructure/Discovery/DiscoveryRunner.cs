using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

/// <summary>
/// One discovery pass (design §4 steps 1-2). For each site: finish jobs a previous run left in Discovered, then read
/// 1-3 result pages per enabled saved search, store new listings, read each listing and screen it. Every step is saved
/// before the next page load, so after a crash or restart the next run carries on where this one stopped.
/// </summary>
public sealed class DiscoveryRunner(
    LeaveNowDbContext db,
    IEnumerable<IJobSite> sites,
    IDelay delay,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options,
    ILogger<DiscoveryRunner> logger)
{
    private bool _anyPageLoaded;

    private DiscoveryPolicy Policy => options.Value.Policy;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var searches = await db.SavedSearches.AsNoTracking().Where(s => s.Enabled).OrderBy(s => s.Id).ToListAsync(cancellationToken);

        foreach (var site in sites)
        {
            var state = await db.SiteStates.SingleAsync(s => s.Site == site.Source, cancellationToken);
            var scan = new SiteScan(site);

            await FinishPendingAsync(scan, preferences, cancellationToken);
            foreach (var search in searches.Where(s => s.Includes(site.Source)))
            {
                await ScanSearchAsync(scan, search, preferences, cancellationToken);
            }

            state.MarkScanned(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("{Site}: {Added} new listings", site.Source, scan.Added);
        }
    }

    private async Task FinishPendingAsync(SiteScan scan, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pending = await db.Jobs
            .Where(j => j.Source == scan.Site.Source && j.Status == JobStatus.Discovered)
            .OrderBy(j => j.Id)
            .ToListAsync(cancellationToken);
        foreach (var job in pending)
        {
            await ScreenAsync(scan, job, preferences, cancellationToken);
        }
    }

    private async Task ScanSearchAsync(SiteScan scan, SavedSearch search, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pages = Policy.PagesToRead(random);
        for (var pageNumber = 1; pageNumber <= pages && !CapReached(scan); pageNumber++)
        {
            var page = await LoadAsync(() => scan.Site.SearchAsync(search, pageNumber, cancellationToken), cancellationToken);
            foreach (var summary in page.Jobs)
            {
                if (CapReached(scan))
                {
                    return;
                }

                if (await IsKnownAsync(scan.Site.Source, summary, cancellationToken))
                {
                    continue;
                }

                var job = JobPosting.Discover(scan.Site.Source, summary, search.Id, clock.GetUtcNow());
                db.Jobs.Add(job);
                await db.SaveChangesAsync(cancellationToken);
                scan.Added++;
                await ScreenAsync(scan, job, preferences, cancellationToken);
            }

            if (!page.HasNextPage)
            {
                return;
            }
        }
    }

    /// <summary>Screens on what the results page showed first, and opens the listing only if the job is still a candidate: fewer page loads, less risk.</summary>
    private async Task ScreenAsync(SiteScan scan, JobPosting job, JobPreferences preferences, CancellationToken cancellationToken)
    {
        if (job.DetailsFetchedAt is null)
        {
            if (JobScreener.Screen(job, preferences) is ScreeningResult.Rejected early)
            {
                job.ApplyScreening(early);
                await db.SaveChangesAsync(cancellationToken);
                return;
            }

            var details = await LoadAsync(() => scan.Site.GetDetailsAsync(job.Url, cancellationToken), cancellationToken);
            job.ApplyDetails(details, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        job.ApplyScreening(JobScreener.Screen(job, preferences));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Every page load after the run's first waits a random, human-like pause.</summary>
    private async Task<T> LoadAsync<T>(Func<Task<T>> load, CancellationToken cancellationToken)
    {
        if (_anyPageLoaded)
        {
            await delay.WaitAsync(Policy.NextPageDelay(random), cancellationToken);
        }

        _anyPageLoaded = true;
        return await load();
    }

    private Task<bool> IsKnownAsync(JobSource source, JobSummary summary, CancellationToken cancellationToken)
    {
        var key = JobDedupe.Key(summary.Title, summary.Company);
        var since = clock.GetUtcNow() - Policy.RepostWindow;
        return db.Jobs.AnyAsync(
            j => (j.Source == source && j.ExternalId == summary.ExternalId) || (j.DedupeKey == key && j.DiscoveredAt >= since),
            cancellationToken);
    }

    private bool CapReached(SiteScan scan) => scan.Added >= Policy.MaxNewJobsPerSiteRun;

    private sealed class SiteScan(IJobSite site)
    {
        public IJobSite Site => site;
        public int Added { get; set; }
    }
}
