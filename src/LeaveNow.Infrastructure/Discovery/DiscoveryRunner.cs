using Hangfire;
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Screening;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

public sealed class DiscoveryRunner(
    LeaveNowDbContext db,
    IEnumerable<IJobSite> sites,
    IBrowserSession browser,
    IBackgroundJobClient backgroundJobs,
    IDelay delay,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options,
    ILogger<DiscoveryRunner> logger)
{
    private bool _anyPageLoaded;
    private readonly HashSet<int> _scoringQueued = [];

    private DiscoveryPolicy Policy => options.Value.Policy;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var searches = await db.SavedSearches.AsNoTracking().Where(s => s.Enabled).OrderBy(s => s.Id).ToListAsync(cancellationToken);

        foreach (var site in sites)
        {
            var state = await db.SiteStates.SingleAsync(s => s.Site == site.Source, cancellationToken);
            if (!state.TryBeginScan(clock.GetUtcNow()))
            {
                logger.LogInformation("{Site} is paused ({Reason}); skipping it", site.Source, state.PauseReason);
                continue;
            }

            var scan = new SiteScan(site, state);
            await FinishPendingAsync(scan, preferences, cancellationToken);
            var siteSearches = searches.Where(s => s.Includes(site.Source)).ToList();
            for (var i = 0; i < siteSearches.Count; i++)
            {
                var fairShare = (Policy.MaxNewJobsPerSiteRun - scan.Added) / (siteSearches.Count - i);
                await ScanSearchAsync(scan, siteSearches[i], scan.Added + fairShare, preferences, cancellationToken);
            }

            state.MarkScanned(clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("{Site}: {Added} new listings", site.Source, scan.Added);
        }

        await QueueUnscoredAsync(cancellationToken);
        await TailoringJobs.EnqueueApprovedAsync(db, backgroundJobs, cancellationToken);
    }

    private async Task QueueUnscoredAsync(CancellationToken cancellationToken)
    {
        var unscored = await db.Jobs
            .Where(j => j.Status == JobStatus.Screened)
            .OrderBy(j => j.Id)
            .Select(j => j.Id)
            .ToListAsync(cancellationToken);
        foreach (var jobId in unscored.Where(id => !_scoringQueued.Contains(id)))
        {
            QueueScoring(jobId);
        }
    }

    private void QueueScoring(int jobId)
    {
        ScoringJobs.Enqueue(backgroundJobs, jobId);
        _scoringQueued.Add(jobId);
    }

    private async Task FinishPendingAsync(SiteScan scan, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pending = await db.Jobs
            .Where(j => j.Source == scan.Site.Source && j.Status == JobStatus.Discovered)
            .OrderBy(j => j.Id)
            .ToListAsync(cancellationToken);
        foreach (var job in pending)
        {
            if (IsPaused(scan))
            {
                return;
            }

            await ScreenAsync(scan, job, preferences, cancellationToken);
        }
    }

    private async Task ScanSearchAsync(SiteScan scan, SavedSearch search, int stopAtAdded, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var pages = Policy.PagesToRead(random);
        for (var pageNumber = 1; pageNumber <= pages; pageNumber++)
        {
            if (IsPaused(scan) || scan.Added >= stopAtAdded)
            {
                return;
            }

            var page = await LoadAsync(scan, "search", () => scan.Site.SearchAsync(search, pageNumber, cancellationToken), cancellationToken);
            if (page is null)
            {
                return;
            }

            foreach (var summary in page.Jobs)
            {
                if (IsPaused(scan) || scan.Added >= stopAtAdded)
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

            var details = await LoadAsync(scan, "details", () => scan.Site.GetDetailsAsync(job.Url, cancellationToken), cancellationToken);
            if (details is null)
            {
                return;
            }

            job.ApplyDetails(details, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        job.ApplyScreening(JobScreener.Screen(job, preferences));
        await db.SaveChangesAsync(cancellationToken);
        if (job.Status == JobStatus.Screened)
        {
            QueueScoring(job.Id);
        }
    }

    private async Task<T?> LoadAsync<T>(SiteScan scan, string what, Func<Task<T>> load, CancellationToken cancellationToken)
        where T : class
    {
        if (_anyPageLoaded)
        {
            await delay.WaitAsync(Policy.NextPageDelay(random), cancellationToken);
        }

        _anyPageLoaded = true;
        try
        {
            var result = await load();
            scan.State.RecordSuccess();
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var problem = exception is SiteProblemException siteProblem ? siteProblem.Problem : SiteProblem.PageFailed;
            var capture = await browser.SaveDebugCaptureAsync($"{scan.Site.Source}-{what}", cancellationToken);
            var now = clock.GetUtcNow();
            var wasPaused = scan.State.IsPaused(now);
            scan.State.RecordProblem(problem, exception.Message, now, Policy);
            if (!wasPaused && scan.State.IsPaused(now))
            {
                db.Notices.Add(Notice.SitePaused(scan.State, now));
            }

            await db.SaveChangesAsync(cancellationToken);
            logger.LogWarning(exception, "{Site} {What} page failed ({Problem}); debug capture: {Capture}", scan.Site.Source, what, problem, capture ?? "none");
            return null;
        }
    }

    private Task<bool> IsKnownAsync(JobSource source, JobSummary summary, CancellationToken cancellationToken)
    {
        var key = JobDedupe.Key(summary.Title, summary.Company);
        var since = clock.GetUtcNow() - Policy.RepostWindow;
        return db.Jobs.AnyAsync(
            j => (j.Source == source && j.ExternalId == summary.ExternalId) || (j.DedupeKey == key && j.DiscoveredAt >= since),
            cancellationToken);
    }

    private bool IsPaused(SiteScan scan) => scan.State.IsPaused(clock.GetUtcNow());

    private sealed class SiteScan(IJobSite site, SiteState state)
    {
        public IJobSite Site => site;
        public SiteState State => state;
        public int Added { get; set; }
    }
}
