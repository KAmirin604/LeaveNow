using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Sites;
using LeaveNow.Infrastructure.Tests.Discovery;
using LeaveNow.Tests;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class RealJobSiteTests
{
    private readonly FakeBrowserSession _browser = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 1, 10, 28, 0, TimeSpan.Zero));

    private IJobSite Create(JobSource source) => source switch
    {
        JobSource.LinkedIn => new LinkedInSite(_browser, _clock),
        _ => new JobStreetSite(_browser, _clock),
    };

    [Fact]
    public async Task A_jobstreet_search_loads_the_search_address_and_reads_the_page()
    {
        var search = new SavedSearch { Keywords = "C#" };
        var address = new Uri("https://my.jobstreet.com/C%23-jobs/in-Malaysia");
        _browser.Pages[address.AbsoluteUri] = new LoadedPage(SiteFixtures.Read("jobstreet", "jobstreet-search-results-20261201-102800"), address);

        var page = await Create(JobSource.JobStreet).SearchAsync(search, 1, CancellationToken.None);

        Assert.Equal([address], _browser.PagesLoaded);
        Assert.Equal(30, page.Jobs.Count);
        Assert.Equal(_clock.Now.AddHours(-6), page.Jobs[0].PostedAt);
    }

    [Fact]
    public async Task A_linkedin_search_that_lands_on_the_login_page_is_logged_out()
    {
        var search = new SavedSearch { Keywords = "C#" };
        var requested = LinkedInPages.SearchUrl(search, 1);
        _browser.Pages[requested.AbsoluteUri] = new LoadedPage("<html><body><h1>Sign in</h1></body></html>", new Uri("https://www.linkedin.com/authwall"));

        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => Create(JobSource.LinkedIn).SearchAsync(search, 1, CancellationToken.None));

        Assert.Equal(SiteProblem.LoggedOut, problem.Problem);
    }

    [Theory]
    [InlineData(JobSource.LinkedIn, "http://www.linkedin.com/jobs/view/4361232312/")]
    [InlineData(JobSource.LinkedIn, "https://www.linkedin.com.evil.example/jobs/view/4361232312/")]
    [InlineData(JobSource.JobStreet, "https://www.linkedin.com/jobs/view/4361232312/")]
    [InlineData(JobSource.JobStreet, "/job/96223920")]
    public async Task A_listing_address_off_the_site_fails_without_loading_anything(JobSource source, string url)
    {
        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => Create(source).GetDetailsAsync(url, CancellationToken.None));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
        Assert.Empty(_browser.PagesLoaded);
    }

    [Fact]
    public async Task A_linkedin_listing_is_read_from_the_loaded_page()
    {
        const string url = "https://www.linkedin.com/jobs/view/4494993653/";
        _browser.Pages[url] = new LoadedPage(SiteFixtures.Read("linkedin", "linkedin-job-details-20261201-101422"), new Uri(url));

        var details = await Create(JobSource.LinkedIn).GetDetailsAsync(url, CancellationToken.None);

        Assert.Equal(ApplyType.InSite, details.ApplyType);
    }
}
