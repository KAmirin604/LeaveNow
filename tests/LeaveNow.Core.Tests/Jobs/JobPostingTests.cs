using LeaveNow.Core.Jobs;

namespace LeaveNow.Core.Tests.Jobs;

public class JobPostingTests
{
    [Fact]
    public void New_job_starts_as_discovered_with_no_score()
    {
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://example.com/1" };

        Assert.Equal(JobStatus.Discovered, job.Status);
        Assert.Null(job.Score);
    }
}
