using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class FixtureJobSiteTests
{
    private static readonly JobSummary First = new("1", "Backend Developer", "Acme", "Penang", "https://jobs.example/1", "RM 9,000 per month", null);
    private static readonly JobSummary Second = new("2", "Frontend Developer", "Acme", null, "https://jobs.example/2", null, null);
    private static readonly SavedSearch Search = new() { Keywords = "Developer" };

    [Fact]
    public async Task Serves_pages_in_order_and_says_whether_another_follows()
    {
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[First], [Second]] });

        var page1 = await site.SearchAsync(Search, 1, CancellationToken.None);
        var page2 = await site.SearchAsync(Search, 2, CancellationToken.None);

        Assert.Equal([First], page1.Jobs);
        Assert.True(page1.HasNextPage);
        Assert.Equal([Second], page2.Jobs);
        Assert.False(page2.HasNextPage);
        Assert.Equal([1, 2], site.PagesRequested);
    }

    [Fact]
    public async Task A_page_past_the_end_is_empty()
    {
        var site = new FixtureJobSite(JobSource.LinkedIn, new SiteFixture { Pages = [[First]] });

        var page = await site.SearchAsync(Search, 3, CancellationToken.None);

        Assert.Empty(page.Jobs);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public async Task A_listing_it_does_not_know_is_a_failed_page()
    {
        var site = new FixtureJobSite(JobSource.JobStreet, new SiteFixture { Pages = [[First]] });

        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => site.GetDetailsAsync(First.Url, CancellationToken.None));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
        Assert.Equal([First.Url], site.DetailsRequested);
    }

    [Fact]
    public async Task A_search_problem_is_thrown_like_a_real_site_would()
    {
        var site = new FixtureJobSite(JobSource.JobStreet, new SiteFixture { SearchProblem = SiteProblem.Captcha });

        var problem = await Assert.ThrowsAsync<SiteProblemException>(() => site.SearchAsync(Search, 1, CancellationToken.None));

        Assert.Equal(SiteProblem.Captcha, problem.Problem);
    }

    [Fact]
    public async Task Loads_sites_from_a_fixture_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-sites-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(path, """
            {
              "LinkedIn": {
                "pages": [[{ "externalId": "li-1", "title": "Backend Developer", "company": "Acme", "location": "Kuala Lumpur",
                             "url": "https://example.com/li-1", "salaryText": "RM 9,000 per month", "postedAt": null }]],
                "details": { "https://example.com/li-1": { "description": "Build APIs.", "applyType": "InSite" } }
              },
              "JobStreet": { "searchProblem": "Captcha" }
            }
            """);
        try
        {
            var sites = FixtureJobSite.LoadFile(path).Select(pair => new FixtureJobSite(pair.Key, pair.Value)).ToList();

            Assert.Equal([JobSource.LinkedIn, JobSource.JobStreet], sites.Select(site => site.Source));
            var page = await sites[0].SearchAsync(Search, 1, CancellationToken.None);
            Assert.Equal("RM 9,000 per month", Assert.Single(page.Jobs).SalaryText);
            Assert.Equal(ApplyType.InSite, (await sites[0].GetDetailsAsync("https://example.com/li-1", CancellationToken.None)).ApplyType);
            var problem = await Assert.ThrowsAsync<SiteProblemException>(() => sites[1].SearchAsync(Search, 1, CancellationToken.None));
            Assert.Equal(SiteProblem.Captcha, problem.Problem);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
