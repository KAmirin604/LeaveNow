using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Browser;

public sealed class CaptchaJobsTests : IDisposable
{
    private static readonly LoadedPage Clear = new("<html><head><title>Jobs | LinkedIn</title></head><body></body></html>", new Uri("https://www.linkedin.com/jobs/"));
    private static readonly LoadedPage Challenge = new("<html><head><title>Security Verification | LinkedIn</title></head><body></body></html>", new Uri("https://www.linkedin.com/checkpoint/challenge/abc"));
    private static readonly LoadedPage Login = new("<html><body><input name='session_password'></body></html>", new Uri("https://www.linkedin.com/login"));
    private static readonly LoadedPage OffSite = new("<html><head><title>Verify</title></head><body></body></html>", new Uri("https://verify.example.test/"));

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeBrowserSession _browser = new();
    private readonly RecordingDelay _delay = new();
    private readonly RecordingJobClient _jobs = new();

    public CaptchaJobsTests() => _browser.Pages[JobSites.All[JobSource.LinkedIn].HomeUrl.AbsoluteUri] = Challenge;

    public void Dispose() => _db.Dispose();

    private async Task PauseOnCaptchaAsync()
    {
        await using var db = _db.Create();
        var state = await db.SiteStates.SingleAsync(s => s.Site == JobSource.LinkedIn);
        state.RecordProblem(SiteProblem.Captcha, "CAPTCHA", _clock.Now, new DiscoveryPolicy());
        await db.SaveChangesAsync();
    }

    private async Task<CaptchaJobs.Outcome> SolveAsync(TimeSpan? timeout = null, params object?[] pages)
    {
        foreach (var page in pages)
        {
            _browser.CurrentPages.Enqueue(page);
        }

        await using var db = _db.Create();
        var options = MsOptions.Create(new BrowserOptions { CaptchaWindowTimeout = timeout ?? TimeSpan.FromMinutes(10) });
        return await new CaptchaJobs(db, _browser, _delay, _clock, _jobs, options, NullLogger<CaptchaJobs>.Instance)
            .SolveAsync(JobSource.LinkedIn, CancellationToken.None);
    }

    private async Task<(SiteState State, List<Notice> Notices)> SavedAsync()
    {
        await using var db = _db.Create();
        return (await db.SiteStates.AsNoTracking().SingleAsync(s => s.Site == JobSource.LinkedIn), await db.Notices.AsNoTracking().ToListAsync());
    }

    private string[] EnqueuedTypes() => _jobs.Created.Select(job => job.Type.Name).ToArray();

    [Fact]
    public async Task Two_clear_checks_in_a_row_resume_the_site_and_restart_applying()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(null, Challenge, Clear, Clear);

        Assert.Equal(CaptchaJobs.Outcome.Gone, outcome);
        Assert.True(_browser.WindowShown);
        Assert.Equal([JobSites.All[JobSource.LinkedIn].HomeUrl], _browser.PagesLoaded);
        var (state, notices) = await SavedAsync();
        Assert.False(state.IsPaused(_clock.Now));
        var notice = Assert.Single(notices);
        Assert.Equal("The CAPTCHA is gone, so LinkedIn is running again.", notice.Text);
        Assert.Null(notice.CaptchaSite);
        Assert.Equal([nameof(ApplyJobs), nameof(TelegramJobs)], EnqueuedTypes());
    }

    [Fact]
    public async Task Closing_the_window_while_the_captcha_is_up_keeps_the_pause_and_offers_the_button_again()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(null, Clear, Challenge, Clear, null);

        Assert.Equal(CaptchaJobs.Outcome.StillThere, outcome);
        var (state, notices) = await SavedAsync();
        Assert.True(state.IsPaused(_clock.Now));
        var notice = Assert.Single(notices);
        Assert.StartsWith("LinkedIn still shows a CAPTCHA, so it stays paused", notice.Text);
        Assert.Equal(JobSource.LinkedIn, notice.CaptchaSite);
        Assert.Equal([nameof(TelegramJobs)], EnqueuedTypes());
    }

    [Fact]
    public async Task A_page_between_two_addresses_breaks_the_run_of_clear_checks()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(null, Clear, new PlaywrightException("Execution context was destroyed"), Clear, null);

        Assert.Equal(CaptchaJobs.Outcome.StillThere, outcome);
    }

    [Fact]
    public async Task A_clear_page_off_the_site_does_not_count_as_solved()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(null, OffSite, OffSite, OffSite, null);

        Assert.Equal(CaptchaJobs.Outcome.StillThere, outcome);
    }

    [Fact]
    public async Task The_window_gives_up_after_the_timeout_checking_every_few_seconds()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(CaptchaJobs.CheckEvery * 3, Challenge, Challenge, Challenge, Clear, Clear);

        Assert.Equal(CaptchaJobs.Outcome.StillThere, outcome);
        Assert.Equal([CaptchaJobs.CheckEvery, CaptchaJobs.CheckEvery, CaptchaJobs.CheckEvery], _delay.Waits);
        Assert.Equal(2, _browser.CurrentPages.Count);
    }

    [Fact]
    public async Task Ending_on_the_login_page_asks_for_a_login_instead()
    {
        await PauseOnCaptchaAsync();

        var outcome = await SolveAsync(null, Challenge, Login, null);

        Assert.Equal(CaptchaJobs.Outcome.LoggedOut, outcome);
        var (state, notices) = await SavedAsync();
        Assert.True(state.IsPaused(_clock.Now));
        Assert.StartsWith("LinkedIn showed its login page instead", Assert.Single(notices).Text);
    }

    [Fact]
    public async Task A_site_no_longer_paused_on_a_captcha_opens_no_window()
    {
        var outcome = await SolveAsync(null, Clear, Clear);

        Assert.Equal(CaptchaJobs.Outcome.NotWaiting, outcome);
        Assert.False(_browser.WindowShown);
        Assert.Empty(_browser.PagesLoaded);
        Assert.EndsWith("isn't paused on a CAPTCHA any more, so there's nothing to solve.", Assert.Single((await SavedAsync()).Notices).Text);
    }
}
