using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Browser;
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
    FormWalk formWalk,
    LeaveNowDbContext db,
    TimeProvider clock,
    IOptions<CaptureOptions> options,
    IOptions<BrowserOptions> browserOptions,
    ILogger<CaptureJobs> logger)
{
    private const string TypedValuesScript = """
        () => Array.from(document.querySelectorAll('input, textarea'))
            .filter(field => ['text', 'email', 'tel', 'number', 'url', 'textarea'].includes(field.type))
            .map(field => field.value)
        """;

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task CaptureAsync(JobSource site, CaptureKind kind, string url, CancellationToken cancellationToken)
    {
        var profile = await ProfileAsync(cancellationToken);

        var loaded = await browser.LoadPageAsync(new Uri(url), cancellationToken);
        var screenshot = await (await browser.PageAsync()).ScreenshotAsync(new() { FullPage = true });

        var terms = CaptureScrubber.TermsFrom(profile, options.Value.ExtraTerms);
        var files = await store.SaveAsync(site, kind, new Uri(url), loaded.Html, screenshot, terms, cancellationToken);
        logger.LogInformation("Captured {Site} {Kind}: raw {Raw}, scrubbed {Scrubbed}", site, kind, files.RawHtml, files.ScrubbedHtml);
    }

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task WalkFormAsync(JobSource site, string url, CancellationToken cancellationToken)
    {
        await browser.ShowWindowAsync();
        var page = await browser.PageAsync();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => closed.TrySetResult();
        page.Context.Close += (_, _) => closed.TrySetResult();
        await page.GotoAsync(url);

        using var walk = formWalk.Begin();
        var timeout = Task.Delay(browserOptions.Value.FormWalkTimeout, clock, cancellationToken);
        var next = walk.NextAsync(cancellationToken);
        while (await Task.WhenAny(next, closed.Task, timeout) == next)
        {
            var request = await next;
            try
            {
                request.Result.TrySetResult(await CaptureCurrentAsync(site, cancellationToken));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Capturing the current {Site} page failed", site);
                request.Result.TrySetException(exception);
            }

            next = walk.NextAsync(cancellationToken);
        }
    }

    internal async Task<CaptureFiles> CaptureCurrentAsync(JobSource site, CancellationToken cancellationToken)
    {
        var profile = await ProfileAsync(cancellationToken);
        var page = await CurrentPageAsync();

        var typed = await page.EvaluateAsync<string[]>(TypedValuesScript);
        var html = await page.ContentAsync();
        var screenshot = await page.ScreenshotAsync(new() { FullPage = true });

        var terms = CaptureScrubber.TermsFrom(profile, ExtraTermsPlusTypedAnswers(typed));
        var files = await store.SaveAsync(site, CaptureKind.ApplyForm, new Uri(page.Url), html, screenshot, terms, cancellationToken);
        logger.LogInformation("Captured {Site} apply form step: raw {Raw}, scrubbed {Scrubbed}", site, files.RawHtml, files.ScrubbedHtml);
        return files;
    }

    private IEnumerable<string> ExtraTermsPlusTypedAnswers(string[] typed) =>
        options.Value.ExtraTerms.Concat(typed.Select(value => value.Trim()).Where(value => value.Length >= 3).Distinct());

    // Some sites open the apply form in a new tab, so the newest open tab is the one the user is looking at.
    private async Task<IPage> CurrentPageAsync()
    {
        var first = await browser.PageAsync();
        return first.Context.Pages.LastOrDefault(page => !page.IsClosed) ?? first;
    }

    private async Task<ProfileData> ProfileAsync(CancellationToken cancellationToken) =>
        (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data
        ?? throw new InvalidOperationException("Save your profile first: the scrubber removes your name, email and phone using it.");
}
