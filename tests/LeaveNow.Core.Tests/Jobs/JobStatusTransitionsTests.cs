using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Tests.Jobs;

public class JobStatusTransitionsTests
{
    [Theory]
    [InlineData(JobStatus.Scored, JobStatus.Notified)]
    [InlineData(JobStatus.Notified, JobStatus.Approved)]
    [InlineData(JobStatus.Notified, JobStatus.Declined)]
    public void Alerts_and_answers_are_allowed(JobStatus from, JobStatus to)
    {
        Assert.True(JobStatusTransitions.CanMove(from, to));
    }

    [Theory]
    [InlineData(JobStatus.Approved, JobStatus.Tailored)]
    [InlineData(JobStatus.Approved, JobStatus.Failed)]
    [InlineData(JobStatus.Tailored, JobStatus.Declined)]
    [InlineData(JobStatus.Failed, JobStatus.Approved)]
    [InlineData(JobStatus.BelowThreshold, JobStatus.Approved)]
    public void Tailoring_cancel_retry_and_dashboard_approval_are_allowed(JobStatus from, JobStatus to)
    {
        Assert.True(JobStatusTransitions.CanMove(from, to));
    }

    [Theory]
    [InlineData(JobStatus.Tailored, JobStatus.Applying)]
    [InlineData(JobStatus.Tailored, JobStatus.NeedsManual)]
    [InlineData(JobStatus.Applying, JobStatus.Applied)]
    [InlineData(JobStatus.Applying, JobStatus.Failed)]
    [InlineData(JobStatus.Applying, JobStatus.Tailored)]
    [InlineData(JobStatus.Failed, JobStatus.Tailored)]
    [InlineData(JobStatus.NeedsManual, JobStatus.Applied)]
    public void Applying_moves_are_allowed(JobStatus from, JobStatus to)
    {
        Assert.True(JobStatusTransitions.CanMove(from, to));
    }

    [Theory]
    [InlineData(JobStatus.Applied, JobStatus.Tailored)]
    [InlineData(JobStatus.Rejected, JobStatus.Applying)]
    [InlineData(JobStatus.Approved, JobStatus.Applying)]
    [InlineData(JobStatus.NeedsManual, JobStatus.Tailored)]
    public void Applying_never_reopens_a_finished_or_unready_job(JobStatus from, JobStatus to)
    {
        Assert.False(JobStatusTransitions.CanMove(from, to));
    }

    [Fact]
    public void Retry_goes_back_to_the_step_that_failed()
    {
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://jobs.example/1" };
        job.MoveTo(JobStatus.Screened);
        job.MoveTo(JobStatus.BelowThreshold);
        job.MoveTo(JobStatus.Approved);
        job.Fail("claims");
        Assert.Equal(JobStatus.Approved, job.RetryTo);

        job.MoveTo(JobStatus.Approved);
        job.MoveTo(JobStatus.Tailored);
        job.MoveTo(JobStatus.Applying);
        job.Fail("form broke");
        Assert.Equal(JobStatus.Tailored, job.RetryTo);

        job.MoveTo(JobStatus.Tailored);
        Assert.Null(job.RetryTo);
    }

    [Theory]
    [InlineData(JobStatus.Rejected, JobStatus.Approved)]
    [InlineData(JobStatus.Applied, JobStatus.Declined)]
    [InlineData(JobStatus.Tailored, JobStatus.Approved)]
    [InlineData(JobStatus.Discovered, JobStatus.Approved)]
    public void A_rejected_or_finished_job_cannot_be_approved_or_cancelled(JobStatus from, JobStatus to)
    {
        Assert.False(JobStatusTransitions.CanMove(from, to));
    }

    [Theory]
    [InlineData(JobStatus.BelowThreshold, JobStatus.Notified)]
    [InlineData(JobStatus.Screened, JobStatus.Notified)]
    [InlineData(JobStatus.Scored, JobStatus.Approved)]
    [InlineData(JobStatus.Approved, JobStatus.Declined)]
    [InlineData(JobStatus.Declined, JobStatus.Approved)]
    public void Only_good_jobs_are_alerted_and_an_answer_is_final(JobStatus from, JobStatus to)
    {
        Assert.False(JobStatusTransitions.CanMove(from, to));
    }
}
