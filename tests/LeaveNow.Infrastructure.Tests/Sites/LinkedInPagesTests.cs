using System.Web;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class LinkedInPagesTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 12, 1, 9, 38, 30, TimeSpan.Zero);
    private static readonly Uri ResultsUrl = new("https://www.linkedin.com/jobs/search-results/?keywords=C%23");
    private const string LoggedInTopBar = "<nav><button componentkey=\"meMenuV2\">Me</button></nav>";

    private static SearchPage Results() =>
        LinkedInPages.ParseSearch(SiteFixtures.Read("linkedin", "linkedin-search-results-20261201-093830"), ResultsUrl, CapturedAt);

    [Fact]
    public void Reads_every_card_on_a_results_page()
    {
        var page = Results();

        Assert.Equal(25, page.Jobs.Count);
        Assert.Equal(
            new JobSummary(
                "4361232312",
                "Fullstack Developer",
                "pitchIN",
                "Kuala Lumpur (Hybrid)",
                "https://www.linkedin.com/jobs/view/4361232312/",
                SalaryText: null,
                PostedAt: null),
            page.Jobs[0]);
        Assert.Equal("Analyst | Full-Stack Developer / Support", page.Jobs[17].Title);
        Assert.Equal("4275557402", page.Jobs[^1].ExternalId);
        Assert.Equal("Tokio Marine Insurance Group (Asia)", page.Jobs[^1].Company);
        Assert.True(page.HasNextPage);
    }

    [Fact]
    public void Reads_the_posted_age_from_a_card_that_shows_it()
    {
        var chubb = Results().Jobs[1];

        Assert.Equal("4486597342", chubb.ExternalId);
        Assert.Equal("Chubb", chubb.Company);
        Assert.Equal("Greater Kuala Lumpur (On-site)", chubb.Location);
        Assert.Equal(CapturedAt.AddDays(-21), chubb.PostedAt);
    }

    [Fact]
    public void The_selected_jobs_detail_panel_adds_no_extra_job()
    {
        var page = Results();

        Assert.Single(page.Jobs, job => job.ExternalId == "4361232312");
        Assert.Equal(25, page.Jobs.Select(job => job.ExternalId).Distinct().Count());
    }

    [Fact]
    public void Reads_a_job_that_applies_on_the_company_site()
    {
        var details = LinkedInPages.ParseDetails(
            SiteFixtures.Read("linkedin", "linkedin-job-details-20261201-094839"), new Uri("https://www.linkedin.com/jobs/view/4361232312/"));

        Assert.Equal(ApplyType.External, details.ApplyType);
        Assert.StartsWith("Are you passionate about building well designed websites and obsessed with detail?", details.Description);
        Assert.EndsWith("Join us in creating the digital capital market hub of Malaysia.", details.Description);
        Assert.Contains("Min 3 years work experience as a developer, preferably in a startup (formal education not required)", details.Description);
        Assert.DoesNotContain("About the job", details.Description);
        Assert.Null(details.SalaryText);
    }

    [Fact]
    public void Reads_a_company_site_apply_button_as_applying_on_the_company_site()
    {
        // As captured on 2026-12-05: the same label on a button that asks to share the profile before opening the site.
        var html = SiteFixtures.Read("linkedin", "linkedin-job-details-20261201-094839")
            .Replace("<a class=", "<button type=\"button\" data-view-name=\"job-apply-button\" class=", StringComparison.Ordinal)
            .Replace("href=\"https://www.linkedin.com/safety/go/", "data-href=\"", StringComparison.Ordinal);

        var details = LinkedInPages.ParseDetails(html, new Uri("https://www.linkedin.com/jobs/view/4361232312/"));

        Assert.Equal(ApplyType.External, details.ApplyType);
    }

    [Fact]
    public void Reads_an_easy_apply_job()
    {
        var details = LinkedInPages.ParseDetails(
            SiteFixtures.Read("linkedin", "linkedin-job-details-20261201-101422"), new Uri("https://www.linkedin.com/jobs/view/4494993653/"));

        Assert.Equal(ApplyType.InSite, details.ApplyType);
        Assert.StartsWith("JOB POSITION : Full Stack Software Engineer ( .NET)", details.Description);
        Assert.EndsWith("1+ years of work experience with Mandarin", details.Description);
    }

    // On 2026-12-03 LinkedIn served logged-in pages with no data-view-name attributes at all; otherwise the same pages.
    [Fact]
    public void Reads_a_results_page_served_without_data_view_name_attributes()
    {
        var html = SiteFixtures.Read("linkedin", "linkedin-search-results-20261201-093830");
        var stripped = System.Text.RegularExpressions.Regex.Replace(html, "\\sdata-view-name=\"[^\"]*\"", "");
        Assert.DoesNotContain("data-view-name=", stripped);

        var expected = LinkedInPages.ParseSearch(html, ResultsUrl, CapturedAt);
        var page = LinkedInPages.ParseSearch(stripped, ResultsUrl, CapturedAt);

        Assert.Equal(25, page.Jobs.Count);
        Assert.Equal(expected.Jobs, page.Jobs);
        Assert.Equal(expected.HasNextPage, page.HasNextPage);
    }

    [Theory]
    [InlineData("linkedin-job-details-20261201-094839", "https://www.linkedin.com/jobs/view/4361232312/")]
    [InlineData("linkedin-job-details-20261201-101422", "https://www.linkedin.com/jobs/view/4494993653/")]
    public void Reads_a_job_page_served_without_data_view_name_attributes(string fixture, string url)
    {
        var html = SiteFixtures.Read("linkedin", fixture);
        var stripped = System.Text.RegularExpressions.Regex.Replace(html, "\\sdata-view-name=\"[^\"]*\"", "");
        Assert.DoesNotContain("data-view-name=", stripped);

        var expected = LinkedInPages.ParseDetails(html, new Uri(url));
        var details = LinkedInPages.ParseDetails(stripped, new Uri(url));

        Assert.Equal(expected, details);
    }

    [Theory]
    [InlineData("https://www.linkedin.com/authwall?trk=job")]
    [InlineData("https://www.linkedin.com/login?session_redirect=%2Fjobs")]
    public void A_redirect_to_the_login_page_is_logged_out(string finalUrl)
    {
        var problem = Assert.Throws<SiteProblemException>(() =>
            LinkedInPages.ParseSearch("<html><body><h1>Sign in</h1></body></html>", new Uri(finalUrl), CapturedAt));

        Assert.Equal(SiteProblem.LoggedOut, problem.Problem);
    }

    [Fact]
    public void A_logged_in_results_page_without_cards_has_failed()
    {
        var html = $"<html><body>{LoggedInTopBar}<main><p>Something new</p></main></body></html>";

        var problem = Assert.Throws<SiteProblemException>(() => LinkedInPages.ParseSearch(html, ResultsUrl, CapturedAt));

        Assert.Equal(SiteProblem.PageFailed, problem.Problem);
    }

    [Fact]
    public void A_search_with_no_matches_is_an_empty_page()
    {
        var html = $"<html><body>{LoggedInTopBar}<main><h2>No matching jobs found.</h2></main></body></html>";

        var page = LinkedInPages.ParseSearch(html, ResultsUrl, CapturedAt);

        Assert.Empty(page.Jobs);
        Assert.False(page.HasNextPage);
    }

    [Fact]
    public void Search_addresses_carry_keywords_location_and_paging()
    {
        var search = new SavedSearch { Keywords = "C# developer", Location = "Kuala Lumpur" };

        var page1 = LinkedInPages.SearchUrl(search, 1);
        var page2 = LinkedInPages.SearchUrl(search, 2);
        var anywhere = LinkedInPages.SearchUrl(new SavedSearch { Keywords = "C# developer" }, 1);

        Assert.Equal("https://www.linkedin.com/jobs/search-results/", page1.GetLeftPart(UriPartial.Path));
        Assert.Equal("C# developer", HttpUtility.ParseQueryString(page1.Query)["keywords"]);
        Assert.Equal("Kuala Lumpur", HttpUtility.ParseQueryString(page1.Query)["location"]);
        Assert.Null(HttpUtility.ParseQueryString(page1.Query)["start"]);
        Assert.Equal("25", HttpUtility.ParseQueryString(page2.Query)["start"]);
        Assert.Equal("106808692", HttpUtility.ParseQueryString(anywhere.Query)["geoId"]);
        Assert.Null(HttpUtility.ParseQueryString(anywhere.Query)["location"]);
    }

    [Theory]
    [InlineData("Singapore", "102454443")]
    [InlineData(" singapore ", "102454443")]
    [InlineData("Malaysia", "106808692")]
    public void Known_countries_go_to_linkedin_as_geo_ids(string location, string geoId)
    {
        var url = LinkedInPages.SearchUrl(new SavedSearch { Keywords = "C# developer", Location = location }, 1);

        Assert.Equal(geoId, HttpUtility.ParseQueryString(url.Query)["geoId"]);
        Assert.Null(HttpUtility.ParseQueryString(url.Query)["location"]);
    }
}
