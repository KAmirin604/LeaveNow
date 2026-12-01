using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Core.Tests.Sites;

public class JobSitesTests
{
    [Theory]
    [InlineData(JobSource.LinkedIn, "https://www.linkedin.com/jobs/search/?keywords=dev", true)]
    [InlineData(JobSource.LinkedIn, "http://www.linkedin.com/jobs/view/1", false)]
    [InlineData(JobSource.LinkedIn, "https://evil-linkedin.com/", false)]
    [InlineData(JobSource.JobStreet, "https://my.jobstreet.com/job/123", true)]
    [InlineData(JobSource.JobStreet, "https://www.linkedin.com/jobs/view/1", false)]
    public void Only_https_pages_on_the_sites_own_domain_count(JobSource site, string url, bool expected)
    {
        Assert.Equal(expected, JobSites.IsOnSite(site, new Uri(url)));
    }

    [Fact]
    public void Every_site_has_its_details()
    {
        Assert.All(Enum.GetValues<JobSource>(), source => Assert.True(JobSites.All.ContainsKey(source)));
    }
}
