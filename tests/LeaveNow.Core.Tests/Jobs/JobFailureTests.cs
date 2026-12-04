using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;

namespace LeaveNow.Core.Tests.Jobs;

public class JobFailureTests
{
    private static JobPosting Approved()
    {
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://example.com/1" };
        job.ApplyScreening(ScreeningResult.Pass);
        job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 60));
        job.MoveTo(JobStatus.Approved);
        return job;
    }

    [Fact]
    public void A_failure_keeps_its_reason_until_the_job_is_retried()
    {
        var job = Approved();

        job.Fail("The summary claims 10 years of Go.");

        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal("The summary claims 10 years of Go.", job.FailReason);

        job.MoveTo(JobStatus.Approved);

        Assert.Null(job.FailReason);
    }
}
