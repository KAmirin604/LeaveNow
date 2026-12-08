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

    [Fact]
    public void The_shown_outcome_depends_only_on_the_status()
    {
        Assert.Equal("Approved: tailoring your resume now", JobDecision.Describe(JobStatus.Approved));
        Assert.Equal("Declined", JobDecision.Describe(JobStatus.Declined));
        Assert.Equal("Later: kept in /pending or /manual", JobDecision.Describe(JobStatus.Notified));
    }
}
