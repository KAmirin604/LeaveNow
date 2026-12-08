using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;

namespace LeaveNow.Core.Tests.Notifications;

public class JobDecisionTests
{
    [Theory]
    [InlineData(JobChoice.Go, JobStatus.Approved)]
    [InlineData(JobChoice.NoGo, JobStatus.Declined)]
    [InlineData(JobChoice.Later, JobStatus.Notified)]
    public void A_tap_on_a_notified_job_decides_it(JobChoice choice, JobStatus expected)
    {
        Assert.Equal(expected, JobDecision.Decide(JobStatus.Notified, choice, null));
    }

    public static TheoryData<JobStatus, JobChoice> DecidedTaps()
    {
        var taps = new TheoryData<JobStatus, JobChoice>();
        foreach (var status in new[] { JobStatus.Approved, JobStatus.Declined, JobStatus.Scored })
        {
            foreach (var choice in Enum.GetValues<JobChoice>())
            {
                taps.Add(status, choice);
            }
        }

        return taps;
    }

    [Theory]
    [MemberData(nameof(DecidedTaps))]
    public void A_tap_on_a_job_that_is_not_notified_is_already_decided(JobStatus current, JobChoice choice)
    {
        Assert.Null(JobDecision.Decide(current, choice, JobStatus.Approved));
    }

    [Theory]
    [InlineData(JobStatus.Failed, JobChoice.Drop, JobStatus.Declined)]
    [InlineData(JobStatus.NeedsManual, JobChoice.Drop, JobStatus.Declined)]
    [InlineData(JobStatus.Tailored, JobChoice.Drop, JobStatus.Declined)]
    [InlineData(JobStatus.Failed, JobChoice.Applied, JobStatus.Applied)]
    public void Drop_and_i_applied_take_a_stuck_job_out_of_the_queue(JobStatus current, JobChoice choice, JobStatus expected)
    {
        Assert.Equal(expected, JobDecision.Decide(current, choice, JobStatus.Tailored));
    }

    [Theory]
    [InlineData(JobStatus.Applied)]
    [InlineData(JobStatus.Applying)]
    [InlineData(JobStatus.Notified)]
    public void Drop_does_nothing_once_the_job_is_applied_running_or_not_yet_approved(JobStatus current)
    {
        Assert.Null(JobDecision.Decide(current, JobChoice.Drop, JobStatus.Tailored));
    }

    [Fact]
    public void Every_move_a_tap_makes_is_an_allowed_status_change()
    {
        foreach (var current in Enum.GetValues<JobStatus>())
        {
            foreach (var choice in Enum.GetValues<JobChoice>())
            {
                foreach (var retryTo in new JobStatus?[] { JobStatus.Approved, JobStatus.Tailored })
                {
                    if (JobDecision.Decide(current, choice, retryTo) is { } next && next != current)
                    {
                        Assert.True(JobStatusTransitions.CanMove(current, next), $"{choice} moves {current} to {next}");
                    }
                }
            }
        }
    }

    [Fact]
    public void The_shown_outcome_depends_only_on_the_status()
    {
        Assert.Equal("Approved: tailoring your resume now", JobDecision.Describe(JobStatus.Approved));
        Assert.Equal("Declined", JobDecision.Describe(JobStatus.Declined));
        Assert.Equal("Later: kept in /pending or /manual", JobDecision.Describe(JobStatus.Notified));
    }
}
