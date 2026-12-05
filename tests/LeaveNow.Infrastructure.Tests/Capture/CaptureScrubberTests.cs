using LeaveNow.Core.Profiles;
using LeaveNow.Infrastructure.Capture;

namespace LeaveNow.Infrastructure.Tests.Capture;

public class CaptureScrubberTests
{
    private static readonly ContactInfo Aisha = new()
    {
        FullName = "Aisha Rahman",
        Email = "aisha.rahman@example.com",
        Phone = "+60 12-345 6789",
        LinkedInUrl = "https://www.linkedin.com/in/aisha-rahman-123",
    };

    [Fact]
    public void Removes_name_email_and_phone_in_common_formats()
    {
        const string html = """
            <header>Aisha Rahman</header><p>Hi Aisha!</p>
            <a href="mailto:aisha.rahman@example.com">mail</a>
            <span>+60 12-345 6789</span><span>012 345 6789</span>
            <h1>Backend Developer</h1>
            """;

        var result = CaptureScrubber.Scrub(html, CaptureScrubber.TermsFrom(Aisha, []));

        Assert.Empty(result.Leftovers);
        Assert.DoesNotContain("Aisha", result.Html);
        Assert.DoesNotContain("Rahman", result.Html);
        Assert.DoesNotContain("aisha.rahman", result.Html);
        Assert.DoesNotContain("345 6789", result.Html);
        Assert.Contains("Backend Developer", result.Html);
        Assert.Contains(CaptureScrubber.Placeholder, result.Html);
    }

    [Fact]
    public void Keeps_structured_job_data_but_drops_executable_scripts()
    {
        const string html = """
            <script>window.__user = {"name":"someone"}</script>
            <script type="application/ld+json">{"@type":"JobPosting","title":"Backend Developer"}</script>
            <h1>Backend Developer</h1>
            """;

        var result = CaptureScrubber.Scrub(html, []);

        Assert.DoesNotContain("window.__user", result.Html);
        Assert.Contains("\"@type\":\"JobPosting\"", result.Html);
    }

    [Fact]
    public void Removes_linkedin_member_ids_profile_links_and_form_tokens()
    {
        const string html = """
            <code>{"entityUrn":"urn:li:fsd_profile:ACoAAB12345xyz"}</code>
            <a href="https://www.linkedin.com/in/someone-else-9/">recruiter</a>
            <input type="hidden" name="csrfToken" value="ajax:123456">
            <meta name="csrf-token" content="tok3n-value">
            """;

        var result = CaptureScrubber.Scrub(html, []);

        Assert.Contains("urn:li:fsd_profile:[removed]", result.Html);
        Assert.DoesNotContain("ACoAAB12345xyz", result.Html);
        Assert.DoesNotContain("someone-else-9", result.Html);
        Assert.DoesNotContain("ajax:123456", result.Html);
        Assert.DoesNotContain("tok3n-value", result.Html);
    }

    [Fact]
    public void Name_parts_match_whole_words_and_skip_connectors()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Ahmad bin Ali" }, []);

        var result = CaptureScrubber.Scrub("<p>Ahmad applied. Cabin crew at Alibaba. Ali says hi.</p>", terms);

        Assert.Equal("<p>[removed] applied. Cabin crew at Alibaba. [removed] says hi.</p>", result.Html);
    }

    [Fact]
    public void Removes_what_apply_forms_show_back()
    {
        const string html = """
            <a href="https://www.linkedin.com/ambry/?x-li-ambry-ep=AQJ5Pk_aErm5bg&amp;v=1">preview</a>
            <div role="radio" aria-label="Aisha_Rahman_Resume.pdf"><span>aisha.rahman.cv.docx</span></div>
            <div><p>Mobile phone number</p><p>123456789</p></div>
            <span data-hj-masked="true">Built <span>payment</span> APIs at Globex</span>
            <span data-hj-suppress="true"><span><span>+60 12-345 6789</span></span></span>
            <div><p>Expected Salary</p><p>9000</p></div>
            <textarea aria-label="Write a cover letter">Dear hiring team, I am Aisha.</textarea>
            <a href="/messaging/compose/?profileUrn=urn%3Ali%3Afsd_profile%3AACoAAB12345xyz">message</a>
            <img src="https://media.licdn.com/dms/image/v2/D56/profile-displayphoto-scale_100_100/B56/0/1?e=1&amp;t=abc">
            <img alt="" src="https://media.licdn.com/dms/image/v2/C56/company-logo_100_100/company-logo_100_100/0/1/universiticontoh_logo?e=2&amp;v=beta">
            <span>Mar 2024 - Present (2 years 10 months)</span><p>Dates</p><div><p>3</p><p>/</p><p>2024</p></div>
            <h1>Backend Developer</h1>
            """;

        var result = CaptureScrubber.Scrub(html, CaptureScrubber.TermsFrom(Aisha, []));

        Assert.Empty(result.Leftovers);
        Assert.Contains("x-li-ambry-ep=[removed]&amp;v=1", result.Html);
        Assert.Contains("aria-label=\"[removed]_Resume.pdf\"", result.Html);
        Assert.Contains("<span>[removed].cv.docx</span>", result.Html);
        Assert.Contains("<p>Mobile phone number</p><p>[removed]</p>", result.Html);
        Assert.Contains("""<span data-hj-masked="true"></span>""", result.Html);
        Assert.Contains("""<span data-hj-suppress="true"></span>""", result.Html);
        Assert.Contains("<p>Expected Salary</p><p>[removed]</p>", result.Html);
        Assert.Contains("""<textarea aria-label="Write a cover letter"></textarea>""", result.Html);
        Assert.Contains("profileUrn=urn%3Ali%3Afsd_profile%3A[removed]\"", result.Html);
        Assert.Contains("""<img src="[removed]">""", result.Html);
        Assert.Contains("""<img alt="" src="[removed]">""", result.Html);
        Assert.DoesNotContain("universiticontoh", result.Html);
        Assert.Contains("<span>[removed]</span>", result.Html);
        Assert.Contains("<div><p>[removed]</p></div>", result.Html);
        Assert.Contains("Backend Developer", result.Html);
        Assert.DoesNotContain("Globex", result.Html);
    }

    [Fact]
    public void Removes_employers_and_schools_from_the_profile()
    {
        var profile = new ProfileData
        {
            Contact = Aisha,
            Roles = [new WorkRole { Title = "Developer", Company = "Initech Berhad" }],
            Education = [new EducationEntry { Institution = "Universiti Contoh" }],
        };

        var result = CaptureScrubber.Scrub(
            """<p>Company</p><p>Initech Berhad</p><button aria-label="Edit Universiti Contoh">Edit</button><h1>Developer</h1>""",
            CaptureScrubber.TermsFrom(profile, []));

        Assert.Equal("""<p>Company</p><p>[removed]</p><button aria-label="Edit [removed]">Edit</button><h1>Developer</h1>""", result.Html);
    }

    [Fact]
    public void Reports_personal_data_it_could_not_remove()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Li Na" }, []);

        var result = CaptureScrubber.Scrub("""<code>{"name":"Li\u0020Na"}</code>""", terms);

        Assert.Equal(["full name"], result.Leftovers);
    }
}
