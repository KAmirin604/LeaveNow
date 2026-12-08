using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Tests;

namespace LeaveNow.Core.Tests.Applying;

public class ApplySchedulerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly ApplyRules Rules = new(TimeSpan.FromMinutes(15), DailyCap: 10, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(8));
    private static readonly ApplyHistory Fresh = new(0, null);

    private static readonly IReadOnlyDictionary<JobSource, SiteApplyState> Live = new Dictionary<JobSource, SiteApplyState>
    {
        [JobSource.LinkedIn] = new(CanApply: true, Paused: false, DryRunOnly: false),
        [JobSource.JobStreet] = new(CanApply: true, Paused: false, DryRunOnly: false),
    };

    private static ApplyCandidate Job(
        int id,
        int sentMinutesAgo = 20,
        JobSource site = JobSource.LinkedIn,
        ApplyType type = ApplyType.InSite,
        bool openQuestion = false,
        bool dryRunDone = false,
        int tailoredMinutesAgo = 30) =>
        new(id, site, type, Now.AddMinutes(-tailoredMinutesAgo), Now.AddMinutes(-sentMinutesAgo), openQuestion, dryRunDone);

    private static ApplyPlan Plan(IReadOnlyList<ApplyCandidate> jobs, ApplyHistory? history = null, IReadOnlyDictionary<JobSource, SiteApplyState>? sites = null) =>
        ApplyScheduler.Plan(jobs, sites ?? Live, history ?? Fresh, Rules, Now);

    [Fact]
    public void Nothing_is_picked_inside_the_cancel_window_or_before_the_pdf_was_sent()
    {
        Assert.Null(Plan([Job(1, sentMinutesAgo: 14)]).Apply);
        Assert.Null(Plan([Job(1) with { ReadyFrom = null }]).Apply);
        Assert.Equal(1, Plan([Job(1, sentMinutesAgo: 15)]).Apply);
    }

    [Fact]
    public void Nothing_is_picked_with_an_open_question()
    {
        Assert.Null(Plan([Job(1, openQuestion: true)]).Apply);
    }

    [Fact]
    public void Nothing_is_picked_inside_the_gap_after_the_last_attempt()
    {
        Assert.Null(Plan([Job(1)], new ApplyHistory(1, Now.AddSeconds(1))).Apply);
        Assert.Equal(1, Plan([Job(1)], new ApplyHistory(1, Now)).Apply);
    }

    [Fact]
    public void The_gap_is_drawn_between_three_and_eight_minutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(3), ApplyScheduler.NextGap(Rules, new FixedRandom(0)));
        Assert.Equal(TimeSpan.FromMinutes(5.5), ApplyScheduler.NextGap(Rules, new FixedRandom(0.5)));
        Assert.True(ApplyScheduler.NextGap(Rules, new FixedRandom(0.999999)) < TimeSpan.FromMinutes(8));
    }

    [Fact]
    public void Nothing_is_picked_at_the_cap_and_the_plan_says_so()
    {
        var atCap = Plan([Job(1)], new ApplyHistory(10, null));
        var under = Plan([Job(1)], new ApplyHistory(9, null));

        Assert.Equal((null, true), (atCap.Apply, atCap.CapReached));
        Assert.Equal((1, false), (under.Apply, under.CapReached));
        Assert.False(Plan([], new ApplyHistory(10, null)).CapReached);
    }

    [Fact]
    public void Nothing_is_picked_on_a_paused_site_or_one_that_cannot_apply()
    {
        var sites = new Dictionary<JobSource, SiteApplyState>
        {
            [JobSource.LinkedIn] = new(CanApply: true, Paused: true, DryRunOnly: false),
            [JobSource.JobStreet] = new(CanApply: false, Paused: false, DryRunOnly: false),
        };

        Assert.Null(Plan([Job(1), Job(2, site: JobSource.JobStreet)], sites: sites).Apply);
    }

    [Fact]
    public void The_oldest_eligible_job_goes_first()
    {
        var jobs = new[] { Job(1, tailoredMinutesAgo: 20, sentMinutesAgo: 16), Job(2, tailoredMinutesAgo: 90, openQuestion: true), Job(3, tailoredMinutesAgo: 60) };

        Assert.Equal(3, Plan(jobs).Apply);
    }

    [Fact]
    public void A_dry_run_job_is_skipped_only_while_its_site_is_dry_run_only()
    {
        var dryRunOnly = new Dictionary<JobSource, SiteApplyState> { [JobSource.LinkedIn] = new(CanApply: true, Paused: false, DryRunOnly: true) };

        Assert.Null(Plan([Job(1, dryRunDone: true)], sites: dryRunOnly).Apply);
        Assert.Equal(2, Plan([Job(1, dryRunDone: true), Job(2)], sites: dryRunOnly).Apply);
        Assert.Equal(1, Plan([Job(1, dryRunDone: true)]).Apply);
    }

    [Fact]
    public void External_jobs_all_go_to_the_user_whatever_the_cap_gap_or_site()
    {
        var sites = new Dictionary<JobSource, SiteApplyState> { [JobSource.LinkedIn] = new(CanApply: false, Paused: true, DryRunOnly: true) };
        var jobs = new[] { Job(1, type: ApplyType.External), Job(2, type: ApplyType.External, sentMinutesAgo: 5), Job(3, type: ApplyType.External) };

        var plan = Plan(jobs, new ApplyHistory(10, Now.AddMinutes(5)), sites);

        Assert.Equal([1, 3], plan.SendToUser);
        Assert.Null(plan.Apply);
    }

    [Fact]
    public void The_cap_counts_only_todays_real_attempts_in_local_time()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("MYT", TimeSpan.FromHours(8), "MYT", "MYT");
        var now = new DateTimeOffset(2026, 12, 4, 16, 30, 0, TimeSpan.Zero);
        ApplicationAttempt Attempt(DateTimeOffset started, bool dryRun = false, ApplyOutcome outcome = ApplyOutcome.Applied)
        {
            var attempt = ApplicationAttempt.Start(1, dryRun, started);
            attempt.Finish(outcome, started);
            return attempt;
        }

        var attempts = new[]
        {
            Attempt(now.AddMinutes(-20)),
            Attempt(now.AddMinutes(-10), outcome: ApplyOutcome.Failed),
            Attempt(now.AddMinutes(-40)),
            Attempt(now.AddMinutes(-5), dryRun: true),
            Attempt(now.AddMinutes(-5), outcome: ApplyOutcome.NeedsManual),
            Attempt(now.AddMinutes(-3), outcome: ApplyOutcome.NeedsAnswer),
        };

        Assert.Equal(2, ApplyScheduler.CountToday(attempts, now, zone));
    }
}
