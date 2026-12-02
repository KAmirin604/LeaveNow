using System.Text.RegularExpressions;

namespace LeaveNow.Infrastructure.Tests.Sites;

/// <summary>
/// Every saved site page is committed, so none may carry contact details or live script. The user's name is checked
/// by hand before a fixture is added: putting it here would commit it.
/// </summary>
public partial class SiteFixtureGuardTests
{
    public static TheoryData<string> Fixtures() => new(SiteFixtures.All.Select(path => Path.GetRelativePath(SiteFixtures.Directory, path)));

    [Fact]
    public void Fixtures_for_both_sites_reach_the_test_output()
    {
        var sites = SiteFixtures.All.Select(path => Path.GetFileName(Path.GetDirectoryName(path))).Distinct();

        Assert.Equal(["jobstreet", "linkedin"], sites.Order());
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_fixture_has_no_email_phone_or_executable_script(string fixture)
    {
        var html = File.ReadAllText(Path.Combine(SiteFixtures.Directory, fixture));

        Assert.Empty(Leaks(html));
    }

    [Theory]
    [InlineData("<p>Write to aisha.rahman@example.com</p>", "email")]
    [InlineData("<p>Call +60 12-345 6789</p>", "phone")]
    [InlineData("<p>Call 012-345 6789</p>", "phone")]
    [InlineData("<p>Call +65 6123 4567</p>", "phone")]
    [InlineData("<script>window.user = {}</script>", "script")]
    [InlineData("<script type=\"text/javascript\" src=\"app.js\"></script>", "script")]
    public void The_guard_catches_contact_details_and_live_script(string html, string leak)
    {
        Assert.Equal([leak], Leaks(html));
    }

    [Fact]
    public void The_guard_allows_data_scripts_and_job_ids()
    {
        const string html = """
            <script type="application/ld+json">{"@type":"WebSite"}</script>
            <script id="chunks" type="application/json">[]</script>
            <div componentkey="job-card-component-ref-4361232312"></div><article data-job-id="96218493"></article>
            """;

        Assert.Empty(Leaks(html));
    }

    private static List<string> Leaks(string html)
    {
        var leaks = new List<string>();
        if (Email().IsMatch(html))
        {
            leaks.Add("email");
        }

        if (MalaysianPhone().IsMatch(html) || InternationalPhone().IsMatch(html))
        {
            leaks.Add("phone");
        }

        if (ExecutableScript().IsMatch(html))
        {
            leaks.Add("script");
        }

        return leaks;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)(?:\+?60[\s-]?|0)1\d[\s-]?\d{3,4}[\s-]?\d{4}(?!\d)")]
    private static partial Regex MalaysianPhone();

    [GeneratedRegex(@"\+\d{1,3}[\s-]\d{1,4}[\s-]\d{3,4}(?:[\s-]?\d{3,4})?(?!\d)")]
    private static partial Regex InternationalPhone();

    [GeneratedRegex(@"<script\b(?![^>]*\btype\s*=\s*[""']?application/(?:ld\+)?json)", RegexOptions.IgnoreCase)]
    private static partial Regex ExecutableScript();
}
