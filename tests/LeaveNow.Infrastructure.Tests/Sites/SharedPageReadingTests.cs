using LeaveNow.Infrastructure.Sites;

namespace LeaveNow.Infrastructure.Tests.Sites;

public class SharedPageReadingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    public static TheoryData<string?, DateTimeOffset?> Ages() => new()
    {
        { "Posted 3 weeks ago3 weeks ago", Now.AddDays(-21) },
        { "53m ago", Now.AddMinutes(-53) },
        { "6h ago•Viewed", Now.AddHours(-6) },
        { "1d ago", Now.AddDays(-1) },
        { "Actively reviewing applicants", null },
        { null, null },
    };

    [Theory]
    [MemberData(nameof(Ages))]
    public void Posted_age_reads_both_sites_relative_dates(string? text, DateTimeOffset? postedAt)
    {
        Assert.Equal(postedAt, PostedAge.Parse(text, Now));
    }

    [Theory]
    [InlineData("<html><head><title>Jobs</title></head><body><iframe src=\"https://challenges.cloudflare.com/turnstile/v0\"></iframe></body></html>")]
    [InlineData("<html><head><title>Just a moment...</title></head><body><p>Checking your browser</p></body></html>")]
    public void A_bot_check_page_looks_like_a_captcha(string html)
    {
        Assert.True(SitePages.LooksLikeCaptcha(HtmlText.Parse(html)));
    }

    public static TheoryData<string> Fixtures() => new(SiteFixtures.All.Select(path => Path.GetRelativePath(SiteFixtures.Directory, path)));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_real_site_page_does_not_look_like_a_captcha(string fixture)
    {
        var html = File.ReadAllText(Path.Combine(SiteFixtures.Directory, fixture));

        Assert.False(SitePages.LooksLikeCaptcha(HtmlText.Parse(html)));
    }

    [Fact]
    public void Text_keeps_one_line_per_paragraph_and_list_item()
    {
        var html = """
            <div id="ad"><p>We need:<ul><li>C# and   .NET</li><li><p>SQL</p></li></ul>Apply <b>today</b>.</p><br>Thanks</div>
            """;
        var element = HtmlText.Parse(html).QuerySelector("#ad")!;

        Assert.Equal("We need:\nC# and .NET\nSQL\nApply today.\nThanks", HtmlText.Lines(element));
    }
}
