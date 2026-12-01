using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Sites;

public class SiteStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DiscoveryPolicy Policy = new();

    [Fact]
    public void A_new_site_is_active_and_dry_run_only()
    {
        var state = new SiteState { Site = JobSource.LinkedIn };

        Assert.False(state.IsPaused(Now));
        Assert.True(state.DryRunOnly);
    }

    [Fact]
    public void A_captcha_pauses_the_site_for_24_hours()
    {
        var state = new SiteState();

        state.RecordProblem(SiteProblem.Captcha, "Unusual activity detected", Now, Policy);

        Assert.Equal(SitePauseReason.Captcha, state.PauseReason);
        Assert.True(state.IsPaused(Now.AddHours(23)));
        Assert.False(state.IsPaused(Now.AddHours(24)));
    }

    [Fact]
    public void Being_logged_out_pauses_the_site_until_it_is_resumed()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.LoggedOut, "Login page shown", Now, Policy);

        Assert.True(state.IsPaused(Now.AddDays(365)));

        state.Resume();

        Assert.False(state.IsPaused(Now));
        Assert.Null(state.PauseReason);
    }

    [Fact]
    public void Three_page_failures_in_a_row_pause_the_site()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);

        Assert.False(state.IsPaused(Now));

        state.RecordProblem(SiteProblem.PageFailed, "Selector .job-card not found", Now, Policy);

        Assert.Equal(SitePauseReason.RepeatedFailures, state.PauseReason);
        Assert.True(state.IsPaused(Now.AddDays(30)));
    }

    [Fact]
    public void A_success_resets_the_failure_count()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);

        state.RecordSuccess();
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);
        state.RecordProblem(SiteProblem.PageFailed, "Timeout", Now, Policy);

        Assert.False(state.IsPaused(Now));
        Assert.Equal(2, state.ConsecutiveFailures);
    }

    [Fact]
    public void A_problem_is_kept_as_the_last_error()
    {
        var state = new SiteState();

        state.RecordProblem(SiteProblem.PageFailed, "Timeout 30000ms exceeded", Now, Policy);

        Assert.Equal("PageFailed: Timeout 30000ms exceeded", state.LastError);
        Assert.Equal(1, state.ConsecutiveFailures);
    }

    [Fact]
    public void A_scan_cannot_begin_while_paused_and_clears_an_expired_pause()
    {
        var state = new SiteState();
        state.RecordProblem(SiteProblem.Captcha, "Unusual activity detected", Now, Policy);

        Assert.False(state.TryBeginScan(Now.AddHours(1)));
        Assert.True(state.TryBeginScan(Now.AddHours(25)));
        Assert.Null(state.PauseReason);
        Assert.Null(state.PausedUntil);
        Assert.Equal(0, state.ConsecutiveFailures);
    }
}
