using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class JobStreetPagesTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 12, 1, 10, 28, 0, TimeSpan.Zero);
    private static readonly Uri ResultsUrl = new("https://my.jobstreet.com/C%23-jobs/in-Malaysia");

    private static SearchPage Results() =>
        JobStreetPages.ParseSearch(SiteFixtures.Read("jobstreet", "jobstreet-search-results-20261201-102800"), ResultsUrl, CapturedAt);

    [Fact]
    public void Reads_every_card_on_a_results_page()
    {
        var page = Results();

        Assert.Equal(30, page.Jobs.Count);
        Assert.Equal(
            new JobSummary(
                "96218493",
                "Developer Programmer",
                "Sin Thye Management Sdn Bhd",
                "Kuala Lumpur Sentral, Kuala Lumpur",
                "https://my.jobstreet.com/job/96218493",
                "RM 6,000 – RM 9,000 per month",
                CapturedAt.AddHours(-6)),
            page.Jobs[0]);
        Assert.Equal("96195947", page.Jobs[^1].ExternalId);
        Assert.Equal("SSI Schaefer Systems (M) Sdn Bhd", page.Jobs[^1].Company);
        Assert.True(page.HasNextPage);
    }

    [Fact]
    public void A_card_without_a_salary_has_none()
    {
        var cognizant = Results().Jobs.Single(job => job.ExternalId == "96223615");

        Assert.Equal("Cognizant", cognizant.Company);
        Assert.Null(cognizant.SalaryText);
        Assert.Equal(CapturedAt.AddHours(-3), cognizant.PostedAt);
    }

    [Fact]
    public void Reads_a_job_page_with_a_salary()
    {
        var details = JobStreetPages.ParseDetails(
            SiteFixtures.Read("jobstreet", "jobstreet-job-details-20261201-101746"), new Uri("https://my.jobstreet.com/job/96223920"));

        Assert.StartsWith("About the Role\nWe are looking for a Fullstack Developer", details.Description);
        Assert.EndsWith("Other relevant perks or benefits", details.Description);
        Assert.Equal(ApplyType.InSite, details.ApplyType);
        Assert.Equal("RM 6,000 – RM 9,000 per month", details.SalaryText);
        Assert.Equal("Damansara Perdana, Selangor", details.Location);
    }

    [Fact]
    public void Reads_a_job_page_without_a_salary()
    {
        var details = JobStreetPages.ParseDetails(
            SiteFixtures.Read("jobstreet", "jobstreet-job-details-20261202-090105"), new Uri("https://my.jobstreet.com/job/96145034"));

        Assert.StartsWith("The PROGRESS GROUP develops and produces complete, tailor-made solutions for the precast concrete industry.", details.Description);
        Assert.EndsWith("Well-structured orientation and training in Cyberjaya and at our headquarters in Italy", details.Description);
        Assert.Equal(ApplyType.InSite, details.ApplyType);
        Assert.Null(details.SalaryText);
        Assert.Equal("Selangor", details.Location);
    }

    [Fact]
    public void Search_addresses_use_the_sites_own_format()
    {
        var search = new SavedSearch { Keywords = "C# developer", Location = "Kuala Lumpur" };

        Assert.Equal("https://my.jobstreet.com/C%23-developer-jobs/in-Kuala-Lumpur", JobStreetPages.SearchUrl(search, 1).AbsoluteUri);
        Assert.Equal("https://my.jobstreet.com/C%23-developer-jobs/in-Kuala-Lumpur?page=2", JobStreetPages.SearchUrl(search, 2).AbsoluteUri);
        Assert.Equal(
            "https://my.jobstreet.com/C%23-developer-jobs/in-Malaysia",
            JobStreetPages.SearchUrl(new SavedSearch { Keywords = "C# developer" }, 1).AbsoluteUri);
    }

    [Fact]
    public void A_search_with_no_results_is_an_empty_page()
    {
        const string html = """<html><body><h1><span data-automation="jobCounter">0 jobs</span></h1></body></html>""";

        var page = JobStreetPages.ParseSearch(html, ResultsUrl, CapturedAt);

        Assert.Empty(page.Jobs);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public void A_results_page_without_cards_or_a_zero_count_has_failed()
    {
        const string html = """<html><body><h1><span data-automation="jobCounter">1,136 jobs</span></h1></body></html>""";

        var problem = Assert.Throws<SiteProblemException>(() => JobStreetPages.ParseSearch(html, ResultsUrl, CapturedAt));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
    }

    [Fact]
    public void A_job_page_without_the_job_layout_has_failed()
    {
        const string html = """<html><body><div data-automation="jobAdDetails">Text outside the job page</div></body></html>""";

        var problem = Assert.Throws<SiteProblemException>(() => JobStreetPages.ParseDetails(html, new Uri("https://my.jobstreet.com/job/1")));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
    }

    [Fact]
    public void A_redirect_to_the_login_service_is_logged_out()
    {
        var problem = Assert.Throws<SiteProblemException>(() =>
            JobStreetPages.ParseSearch("<html><body><form></form></body></html>", new Uri("https://login.seek.com/login"), CapturedAt));

        Assert.Equal(SiteProblem.LoggedOut, problem.Problem);
    }
}
