using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Sites;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Browser;

/// <summary>
/// Opens a site paused on a CAPTCHA in the on-screen window for the user to solve by hand, and resumes the site once
/// its pages are clear. LeaveNow only watches the page; it never clicks, types or solves anything on it.
/// </summary>
public sealed class CaptchaJobs(
    LeaveNowDbContext db,
    IBrowserSession browser,
    IDelay delay,
    TimeProvider clock,
    IBackgroundJobClient jobs,
    IOptions<BrowserOptions> options,
    ILogger<CaptchaJobs> logger)
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(3);

    /// <summary>Clear checks in a row before the site resumes, so a page passing between two addresses isn't taken as solved.</summary>
    public const int ClearChecksNeeded = 2;

    public enum Outcome { Gone, StillThere, LoggedOut, NotWaiting }

    public static void Enqueue(IBackgroundJobClient jobs, JobSource site) =>
        jobs.Enqueue<CaptchaJobs>(captcha => captcha.SolveAsync(site, CancellationToken.None));

    public static bool IsWaiting(SiteState state, DateTimeOffset now) =>
        state.PauseReason == SitePauseReason.Captcha && state.IsPaused(now);

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task<Outcome> SolveAsync(JobSource site, CancellationToken cancellationToken)
    {
        var state = await db.SiteStates.SingleAsync(s => s.Site == site, cancellationToken);
        var outcome = IsWaiting(state, clock.GetUtcNow())
            ? await WatchAsync(site, cancellationToken)
            : Outcome.NotWaiting;

        var now = clock.GetUtcNow();
        switch (outcome)
        {
            case Outcome.Gone:
                state.Resume();
                db.Notices.Add(Notice.CaptchaGone(site, now));
                break;
            case Outcome.StillThere:
                db.Notices.Add(Notice.CaptchaStillThere(site, now));
                break;
            case Outcome.LoggedOut:
                db.Notices.Add(Notice.CaptchaLoggedOut(site, now));
                break;
            case Outcome.NotWaiting:
                db.Notices.Add(Notice.CaptchaNotWaiting(site, now));
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (outcome == Outcome.Gone)
        {
            ApplyJobs.Enqueue(jobs);
        }

        TelegramJobs.Enqueue(jobs);
        logger.LogInformation("{Site} CAPTCHA window closed: {Outcome}", site, outcome);
        return outcome;
    }

    private async Task<Outcome> WatchAsync(JobSource site, CancellationToken cancellationToken)
    {
        await browser.ShowWindowAsync();
        try
        {
            await browser.LoadPageAsync(JobSites.All[site].HomeUrl, cancellationToken);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            logger.LogWarning(exception, "{Site} page for the CAPTCHA didn't load", site);
        }

        var checks = Math.Max(1, (int)(options.Value.CaptchaWindowTimeout / CheckEvery));
        var lastProblem = SiteProblem.Captcha;
        var clear = 0;
        for (var check = 0; check < checks; check++)
        {
            LoadedPage? page;
            try
            {
                page = await browser.CurrentPageAsync();
            }
            catch (PlaywrightException)
            {
                page = null;
                clear = 0;
                await delay.WaitAsync(CheckEvery, cancellationToken);
                continue;
            }

            if (page is null)
            {
                break;
            }

            var blocked = SitePages.BlockedBy(site, page.Html, page.Url);
            if (blocked is null && JobSites.IsOnSite(site, page.Url))
            {
                if (++clear >= ClearChecksNeeded)
                {
                    return Outcome.Gone;
                }
            }
            else
            {
                clear = 0;
                lastProblem = blocked ?? lastProblem;
            }

            await delay.WaitAsync(CheckEvery, cancellationToken);
        }

        return lastProblem == SiteProblem.LoggedOut ? Outcome.LoggedOut : Outcome.StillThere;
    }
}
