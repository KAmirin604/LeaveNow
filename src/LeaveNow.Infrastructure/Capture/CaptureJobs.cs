using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace LeaveNow.Infrastructure.Capture;

public sealed class CaptureJobs(
    IBrowserSession browser,
    CaptureStore store,
    LeaveNowDbContext db,
    IDelay delay,
    IOptions<CaptureOptions> options,
    ILogger<CaptureJobs> logger)
{
    /// <summary>Opens <paramref name="url"/> in LeaveNow's logged-in Chrome and saves it raw and scrubbed (see <see cref="CaptureStore"/>).</summary>
    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task CaptureAsync(JobSource site, CaptureKind kind, string url, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Save your profile first: the scrubber removes your name, email and phone using it.");

        var page = await browser.PageAsync();
        // JobStreet keeps loading background requests and never fires "load"; SettleTime covers rendering.
        await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await delay.WaitAsync(options.Value.SettleTime, cancellationToken);
        var html = await page.ContentAsync();
        var screenshot = await page.ScreenshotAsync(new() { FullPage = true });

        var terms = CaptureScrubber.TermsFrom(profile.Data.Contact, options.Value.ExtraTerms);
        var files = await store.SaveAsync(site, kind, new Uri(url), html, screenshot, terms, cancellationToken);
        logger.LogInformation("Captured {Site} {Kind}: raw {Raw}, scrubbed {Scrubbed}", site, kind, files.RawHtml, files.ScrubbedHtml);
    }
}
