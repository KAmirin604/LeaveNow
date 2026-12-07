using System.Text.RegularExpressions;
using LeaveNow.Infrastructure.Capture;

namespace LeaveNow.Infrastructure.Tests.Sites;

/// <summary>
/// Every saved site page is committed, so none may carry contact details, live script, or the personal data apply forms
/// show back. The user's name, employers and schools are checked by hand before a fixture is added: putting them here
/// would commit them.
/// </summary>
public partial class SiteFixtureGuardTests
{
    public static TheoryData<string> Fixtures() => new(SiteFixtures.All.Select(path => Path.GetRelativePath(SiteFixtures.Directory, path)));

    [Fact]
    public void Fixtures_for_both_sites_and_their_apply_forms_reach_the_test_output()
    {
        var folders = SiteFixtures.All.Select(path => Path.GetFileName(Path.GetDirectoryName(path))).Distinct();

        Assert.Equal(["jobstreet", "jobstreet-apply", "linkedin", "linkedin-apply"], folders.Order());
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_fixture_has_no_personal_data_or_executable_script(string fixture)
    {
        var html = File.ReadAllText(Path.Combine(SiteFixtures.Directory, fixture));

        Assert.Empty(Leaks(html));
    }

    [Theory]
    [InlineData("<p>Write to aisha.rahman@example.com</p>", "email")]
    [InlineData("<p>Call +60 12-345 6789</p>", "phone")]
    [InlineData("<p>Call 012-345 6789</p>", "phone")]
    [InlineData("<p>Call +65 6123 4567</p>", "phone")]
    [InlineData("<div><p>Mobile phone number</p><p>123456789</p></div>", "phone")]
    [InlineData("<script>window.user = {}</script>", "script")]
    [InlineData("<script type=\"text/javascript\" src=\"app.js\"></script>", "script")]
    [InlineData("<a href=\"https://www.linkedin.com/ambry/?x-li-ambry-ep=AQJ5Pk_aErm5bg\">preview</a>", "resume link")]
    [InlineData("<a href=\"/compose/?profileUrn=urn%3Ali%3Afsd_profile%3AACoAAB12345xyz\">message</a>", "member id")]
    [InlineData("<code>urn:li:member:123456789</code>", "member id")]
    [InlineData("<div role=\"radio\" aria-label=\"Aisha_Rahman_Resume.pdf\"></div>", "resume file name")]
    [InlineData("<span>aisha.cv.docx</span>", "resume file name")]
    [InlineData("<span data-hj-masked=\"true\">Built payment APIs</span>", "masked text")]
    [InlineData("<span data-hj-suppress=\"true\"><span>+[removed]</span></span>", "masked text")]
    [InlineData("<div><p>Current Salary</p><p>5000</p></div>", "salary")]
    [InlineData("<textarea aria-label=\"Write a cover letter\">Dear hiring team</textarea>", "typed text")]
    [InlineData("<img src=\"https://media.licdn.com/dms/image/v2/D56/profile-displayphoto-scale_100_100/B56/0/1\">", "linkedin image")]
    [InlineData("<img src=\"https://media.licdn.com/dms/image/v2/C56/company-logo_100_100/company-logo_100_100/0/1/universiticontoh_logo?e=2\">", "linkedin image")]
    public void The_guard_catches_personal_data_and_live_script(string html, string leak)
    {
        Assert.Equal([leak], Leaks(html));
    }

    [Fact]
    public void The_guard_allows_data_scripts_job_ids_and_scrubbed_values()
    {
        const string html = """
            <script type="application/ld+json">{"@type":"WebSite"}</script>
            <script id="chunks" type="application/json">[]</script>
            <div componentkey="job-card-component-ref-4361232312"></div><article data-job-id="96218493"></article>
            <a href="https://www.linkedin.com/ambry/?x-li-ambry-ep=[removed]">preview</a>
            <a href="/compose/?profileUrn=urn%3Ali%3Afsd_profile%3A[removed]">message</a>
            <span data-testid="resume-upload">[removed]_[removed]_Resume.pdf</span>
            <span data-hj-suppress="true"></span><div><p>Current Salary</p><p>[removed]</p></div>
            <textarea aria-label="Write a cover letter"></textarea><p>1/4 pages</p><p>12/4/2026</p>
            """;

        Assert.Empty(Leaks(html));
    }

    private static List<string> Leaks(string html)
    {
        var checks = new (string Leak, bool Found)[]
        {
            ("email", Email().IsMatch(html)),
            ("phone", MalaysianPhone().IsMatch(html) || InternationalPhone().IsMatch(html) || BareSubscriberNumber().IsMatch(html)),
            ("script", ExecutableScript().IsMatch(html)),
            ("resume link", ResumeLink().IsMatch(html)),
            ("member id", MemberId().IsMatch(html) || MemberUrn().IsMatch(html)),
            ("resume file name", DocumentName().Matches(html).Any(match => NamesSomeone(match.Groups["stem"].Value))),
            ("masked text", MaskedText().IsMatch(html)),
            ("salary", SalaryValue().IsMatch(html)),
            ("typed text", TypedText().IsMatch(html)),
            ("linkedin image", LinkedInImage().IsMatch(html)),
        };
        return checks.Where(check => check.Found).Select(check => check.Leak).ToList();
    }

    /// <summary>A document name is fine once nothing but generic words is left, such as "[removed]_Resume".</summary>
    private static bool NamesSomeone(string stem) =>
        GenericFileWords().Replace(stem.Replace(CaptureScrubber.Placeholder, " "), " ").Trim().Length > 0;

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)(?:\+?60[\s-]?|0)1\d[\s-]?\d{3,4}[\s-]?\d{4}(?!\d)")]
    private static partial Regex MalaysianPhone();

    [GeneratedRegex(@"\+\d{1,3}[\s-]\d{1,4}[\s-]\d{3,4}(?:[\s-]?\d{3,4})?(?!\d)")]
    private static partial Regex InternationalPhone();

    /// <summary>LinkedIn's review page prints the number without its leading 0, as the whole text of a paragraph.</summary>
    [GeneratedRegex(@">\s*1\d(?:[\s-]?\d){6,8}\s*<")]
    private static partial Regex BareSubscriberNumber();

    [GeneratedRegex(@"<script\b(?![^>]*\btype\s*=\s*[""']?application/(?:ld\+)?json)", RegexOptions.IgnoreCase)]
    private static partial Regex ExecutableScript();

    [GeneratedRegex(@"x-li-ambry-ep=(?!\[removed\])", RegexOptions.IgnoreCase)]
    private static partial Regex ResumeLink();

    [GeneratedRegex(@"\bACoA[A-Za-z0-9_-]{6,}")]
    private static partial Regex MemberId();

    [GeneratedRegex(@"urn(?::|%3A)li(?::|%3A)(?:fsd_profile|fs_miniProfile|fs_profile|member|guideJobs)(?::|%3A)(?!\[removed\])[A-Za-z0-9_-]", RegexOptions.IgnoreCase)]
    private static partial Regex MemberUrn();

    [GeneratedRegex(@"(?<stem>[\p{L}\p{N}_.\-\[\]]+)\.(?:pdf|docx?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentName();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:resume|resumé|cv|curriculum|vitae|latest|final|updated|\d+)(?![\p{L}\p{N}])|[_.\-\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex GenericFileWords();

    /// <summary>A masked element may hold only tags and scrubbed text.</summary>
    [GeneratedRegex(@"<(?<tag>[a-z][a-z0-9]*)\b[^>]*\bdata-(?:hj-masked|hj-suppress|adora-mask)\b[^>]*>(?!(?:\s|\[removed\]|<[^>]*>)*</\k<tag>\s*>)", RegexOptions.IgnoreCase)]
    private static partial Regex MaskedText();

    [GeneratedRegex(@"<p\b[^>]*>[^<]*\bsalary\b[^<]*</p>\s*<p\b[^>]*>(?!\[removed\]</p>|</p>)", RegexOptions.IgnoreCase)]
    private static partial Regex SalaryValue();

    [GeneratedRegex(@"<textarea\b[^>]*>(?!</textarea)", RegexOptions.IgnoreCase)]
    private static partial Regex TypedText();

    /// <summary>Profile photos, and logos whose file names spell out the user's employers and schools.</summary>
    [GeneratedRegex(@"media\.licdn\.com/dms/image/", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInImage();
}
