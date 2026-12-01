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
    public void Reports_personal_data_it_could_not_remove()
    {
        var terms = CaptureScrubber.TermsFrom(new ContactInfo { FullName = "Li Na" }, []);

        var result = CaptureScrubber.Scrub("""<code>{"name":"Li\u0020Na"}</code>""", terms);

        Assert.Equal(["full name"], result.Leftovers);
    }
}
