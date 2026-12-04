using System.Text.RegularExpressions;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Resumes;
using LeaveNow.Infrastructure.Tailoring;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace LeaveNow.Infrastructure.Tests.Tailoring;

public partial class QuestPdfResumeRendererTests
{
    private static readonly string[] SectionHeadings =
        ["Summary", "Skills", "Experience", "Projects", "Education", "Certifications", "Achievements", "Languages"];

    private readonly QuestPdfResumeRenderer renderer = new();

    public QuestPdfResumeRendererTests() => QuestPDF.Settings.License = LicenseType.Community;

    [Fact]
    public void Reads_back_the_name_roles_and_skills_with_sections_in_order()
    {
        var resume = Typical();

        var text = Text(renderer.Render(resume));
        var flat = Flat(text);

        Assert.Contains("Aisha Rahman", flat);
        Assert.Contains("aisha@example.com | +60 12-345 6789 | Kuala Lumpur | linkedin.com/in/aisha", flat);
        foreach (var role in resume.Roles)
        {
            Assert.Contains(role.Title, flat);
            Assert.Contains(role.Company, flat);
        }
        foreach (var skill in resume.Skills.SelectMany(group => group.Skills))
        {
            Assert.Contains(skill, flat);
        }
        Assert.Contains("Malay (Native)", flat);

        var positions = SectionHeadings.Select(heading => HeadingIndex(text, heading)).ToList();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void A_typical_resume_is_one_or_two_pages()
    {
        var pages = PageCount(renderer.Render(Typical()));

        Assert.InRange(pages, 1, 2);
    }

    [Fact]
    public void Ten_long_roles_fit_on_two_pages_with_the_newest_roles_whole()
    {
        var roles = Enumerable.Range(0, 10).Select(i => new ResumeRole(
            $"Engineer Grade {10 - i}",
            $"Company{i}",
            "Kuala Lumpur",
            $"{2023 - 2 * i}-01",
            i == 0 ? "Present" : $"{2024 - 2 * i}-12",
            Enumerable.Range(0, 5).Select(b =>
                $"Role{i}Bullet{b} delivered a long running initiative that improved reliability, throughput and cost across " +
                "several teams and services while mentoring engineers").ToList())).ToList();
        var resume = Typical() with { Roles = roles };

        var pdf = renderer.Render(resume);
        var flat = Flat(Text(pdf));

        Assert.Equal(2, PageCount(pdf));
        foreach (var role in roles.Take(2))
        {
            foreach (var bullet in role.Bullets)
            {
                Assert.Contains(bullet, flat);
            }
        }
        foreach (var role in roles)
        {
            Assert.Contains(role.Company, flat);
        }
        Assert.DoesNotContain(roles[^1].Bullets[^1], flat);
    }

    [Fact]
    public void Empty_sections_leave_no_heading()
    {
        var resume = Typical() with { Projects = [], Certifications = [], Achievements = [], Languages = [] };

        var text = Text(renderer.Render(resume));

        Assert.True(HeadingIndex(text, "Experience") >= 0);
        Assert.Equal(-1, HeadingIndex(text, "Projects"));
        Assert.Equal(-1, HeadingIndex(text, "Certifications"));
        Assert.Equal(-1, HeadingIndex(text, "Achievements"));
        Assert.Equal(-1, HeadingIndex(text, "Languages"));
    }

    private static ResumeDocument Typical() => new(
        new ContactInfo
        {
            FullName = "Aisha Rahman",
            Email = "aisha@example.com",
            Phone = "+60 12-345 6789",
            Location = "Kuala Lumpur",
            LinkedInUrl = "linkedin.com/in/aisha",
        },
        "Backend engineer with eight years building payment systems on .NET.",
        [new SkillGroup("", ["C#", ".NET", "React", "SQL Server", "PostgreSQL"])],
        [
            new ResumeRole("Senior Software Engineer", "Acme Sdn Bhd", "Kuala Lumpur", "2021-03", "Present",
                ["Built a payments API in ASP.NET Core serving 2 million requests a day", "Led a team of four engineers"]),
            new ResumeRole("Software Engineer", "Globex Berhad", "Petaling Jaya", "2018-01", "2021-02",
                ["Moved nightly batch jobs to a queue, cutting settlement time from hours to minutes", "Wrote the reconciliation service"]),
            new ResumeRole("Junior Developer", "Initech", "Cyberjaya", "2016-06", "2017-12",
                ["Maintained the internal reporting site"]),
        ],
        [new ResumeProject("LedgerLite", "A small double-entry ledger library.", ["C#", "PostgreSQL"], "github.com/aisha/ledgerlite")],
        [new EducationEntry { Institution = "Universiti Malaya", Qualification = "BSc Computer Science", StartDate = "2012", EndDate = "2016" }],
        ["Azure Developer Associate"],
        ["Speaker at .NET Conf Malaysia 2023"],
        [new LanguageEntry { Language = "Malay", Level = "Native" }, new LanguageEntry { Language = "English", Level = "Professional working" }]);

    // Headings sit on their own line, so matching a whole line keeps a word like "Skills" in body text from counting.
    private static int HeadingIndex(string text, string heading) =>
        Regex.Match(text, $"(?m)^{heading}\\s*$") is { Success: true } match ? match.Index : -1;

    private static string Text(byte[] pdf) => PdfText.Extract(pdf);

    // A wrapped line reads back with a line break inside it.
    private static string Flat(string text) => Whitespace().Replace(text, " ");

    private static int PageCount(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
