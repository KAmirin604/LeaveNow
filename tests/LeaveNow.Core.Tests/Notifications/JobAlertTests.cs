using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Scoring;

namespace LeaveNow.Core.Tests.Notifications;

public class JobAlertTests
{
    private static JobAlert Alert(string title = "Backend Developer", IReadOnlyList<string>? missing = null) => new(
        7,
        title,
        "Acme",
        "Kuala Lumpur",
        "RM 8,000 - 9,000",
        "https://www.linkedin.com/jobs/view/7?a=1&b=2",
        83,
        new ScoreBreakdown(90, 80, 70, 80),
        ["C#", "PostgreSQL"],
        missing ?? ["Go"]);

    [Theory]
    [InlineData(JobSource.LinkedIn, ApplyType.InSite, "Acme, Kuala Lumpur\nQuick apply on LinkedIn\nSalary:")]
    [InlineData(JobSource.JobStreet, ApplyType.InSite, "Acme, Kuala Lumpur\nQuick apply on JobStreet\nSalary:")]
    [InlineData(JobSource.LinkedIn, ApplyType.External, "Acme, Kuala Lumpur\nApply on the company's site. Get resume tailors one for you to send there.\nSalary:")]
    [InlineData(JobSource.LinkedIn, ApplyType.Unknown, "Acme, Kuala Lumpur\nSalary:")]
    public void Says_how_the_job_is_applied_to(JobSource source, ApplyType applyType, string expected)
    {
        Assert.Contains(expected, (Alert() with { Source = source, ApplyType = applyType }).ToHtml());
    }

    [Fact]
    public void A_company_site_job_is_headed_apply_yourself_and_others_are_not()
    {
        Assert.StartsWith("<b>Apply yourself: Backend Developer</b>", (Alert() with { ApplyType = ApplyType.External }).ToHtml());
        Assert.StartsWith("<b>Backend Developer</b>", (Alert() with { ApplyType = ApplyType.InSite }).ToHtml());
        Assert.StartsWith("<b>Backend Developer</b>", Alert().ToHtml());
    }

    [Fact]
    public void Shows_the_job_its_score_and_reasons_and_link()
    {
        var html = Alert().ToHtml();

        Assert.Equal(
            """
            <b>Backend Developer</b>
            Acme, Kuala Lumpur
            Salary: RM 8,000 - 9,000
            Score <b>83</b> (skills 90, seniority 80, domain 70, location and salary 80)
            <a href="https://www.linkedin.com/jobs/view/7?a=1&amp;b=2">Open the listing</a>

            Top matches:
            - C#
            - PostgreSQL

            Missing skills:
            - Go
            """.ReplaceLineEndings("\n"),
            html);
    }

    [Fact]
    public void Ad_text_is_escaped()
    {
        var html = Alert(title: "<b>Dev</b> & Co").ToHtml();

        Assert.StartsWith("<b>&lt;b&gt;Dev&lt;/b&gt; &amp; Co</b>\n", html);
    }

    [Fact]
    public void A_huge_missing_skills_list_is_cut_to_fit_one_message()
    {
        var missing = Enumerable.Range(1, 1000).Select(i => $"Skill number {i}").ToList();
        Assert.True(missing.Sum(skill => skill.Length) >= 10_000);

        var html = Alert(missing: missing).ToHtml(JobDecision.Describe(JobStatus.Approved));

        Assert.True(html.Length < JobAlert.MaxLength, $"{html.Length} characters");
        Assert.Matches(@"\n- and \d+ more$", html);
    }

    [Fact]
    public void A_single_huge_field_is_cut_too()
    {
        var html = Alert(missing: [new string('x', 10_000)], title: new string('y', 10_000)).ToHtml();

        Assert.True(html.Length < JobAlert.MaxLength, $"{html.Length} characters");
        Assert.Contains("…", html);
    }

    [Fact]
    public void An_answer_is_shown_on_top()
    {
        var html = Alert().ToHtml("NO GO: Declined");

        Assert.StartsWith("<b>NO GO: Declined</b>\n\n<b>Backend Developer</b>", html);
    }
}
