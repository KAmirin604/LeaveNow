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
        ["SUMMARY", "WORK EXPERIENCE", "EDUCATION", "PROJECTS", "ACHIEVEMENTS", "SKILLS", "CERTIFICATIONS"];

    [Fact]
    public void Renders_group_titles_once_and_styles_selected_words_without_printing_tags()
    {
        var project = new ResumeProject("App", "", "Built [u]tools[/u]", [], "") { Subheading = "Academic Projects" };
        var pdf = renderer.Render(Typical() with
        {
            Summary = "Built [b]Zebra[/b] with [i]Quartz[/i]",
            Projects = [project, project with { Name = "Demo" }],
            Achievements = ["## Honours", "Gold medal"],
        });
        var text = Flat(Text(pdf));
        Assert.Single(Regex.Matches(text, "Academic Projects"));
        Assert.Contains("Honours", text);
        Assert.DoesNotContain("##", text);
        Assert.DoesNotContain("[/", text);
        using var doc = PdfDocument.Open(pdf);
        var letters = doc.GetPage(1).Letters;
        Assert.Contains(letters, l => l.Value == "Z" && l.FontName.Contains("Bold"));
        Assert.Contains(letters, l => l.Value == "Q" && l.FontName.Contains("Italic"));
    }

    private readonly QuestPdfResumeRenderer renderer = new();

    public QuestPdfResumeRendererTests() => QuestPDF.Settings.License = LicenseType.Community;

    [Fact]
    public void Reads_back_the_header_roles_and_skills_with_capital_headings_in_order()
    {
        var resume = Typical();

        var text = Text(renderer.Render(resume));
        var flat = Flat(text);

        Assert.Contains("Aisha Rahman", flat);
        Assert.Contains("12 Jalan Example, Kuala Lumpur", flat);
        Assert.Contains("+60 12-345 6789 – aisha@example.com", flat);
        foreach (var role in resume.Roles)
        {
            Assert.Contains(role.Title, flat);
            Assert.Contains(role.Company, flat);
        }
        foreach (var skill in resume.Skills.SelectMany(group => group.Skills))
        {
            Assert.Contains(skill, flat);
        }

        var positions = SectionHeadings.Select(heading => HeadingIndex(text, heading)).ToList();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void Renders_nested_courses_and_project_points_with_clickable_contact_and_project_links()
    {
        var resume = Typical();
        var pdf = renderer.Render(resume with
        {
            Contact = resume.Contact with { GitHubUrl = "github.com/example" },
            Projects = [new ResumeProject("Example", "", "Built a tool\nAdded reports\n• Second point\n○ More details", [], "https://example.org/demo")],
            Certifications = ["Cloud certificate\nNetworking course\nStorage course", "Legacy certificate"],
        });
        using var document = PdfDocument.Open(pdf);
        var links = document.GetPages().SelectMany(p => p.GetHyperlinks()).Select(l => l.Uri.ToString()).ToList();
        Assert.Contains("mailto:aisha@example.com", links);
        Assert.Contains("https://linkedin.com/in/aisha", links);
        Assert.Contains("https://github.com/example", links);
        Assert.Contains("https://example.org/demo", links);
        var flat = Flat(Text(pdf));
        Assert.Contains("○", flat);
        Assert.Contains("Networking course", flat);
        Assert.Contains("Legacy certificate", flat);
        Assert.Contains("Added reports", flat);
        Assert.Matches("•\\s*Second point\\s*○\\s*More details", flat);
    }

    [Fact]
    public void Prints_optional_cgpa_once_next_to_the_degree_and_preserves_other_details()
    {
        var school = new EducationEntry { Qualification = "BSc (Honours)", Cgpa = "3.8027", Details = "CGPA: 3.8027; Dean's List" };
        var resume = Typical() with { Education = [school, new EducationEntry { Qualification = "Diploma" }] };
        var text = Flat(Text(renderer.Render(resume)));
        Assert.Contains("BSc (Honours) | CGPA: 3.8027", text);
        Assert.Single(Regex.Matches(text, "CGPA"));
        Assert.Contains("Dean's List", text);
    }

    [Fact]
    public void Writes_dates_as_month_names_and_years_with_a_dash()
    {
        var flat = Flat(Text(renderer.Render(Typical())));

        Assert.Contains("March 2021 – Present", flat);
        Assert.Contains("January 2018 – February 2021", flat);
        Assert.Contains("Class of 2016", flat);
        Assert.DoesNotContain("2012 – 2016", flat);
        Assert.DoesNotContain("2021-03", flat);
    }

    [Fact]
    public void Writes_one_line_per_skill_group_then_the_ungrouped_skills_then_languages()
    {
        var text = Text(renderer.Render(Typical()));
        var flat = Flat(text);

        var backend = flat.IndexOf("Backend: C#, .NET, ASP.NET Core", StringComparison.Ordinal);
        var cloud = flat.IndexOf("Data & Cloud: PostgreSQL, SQL Server", StringComparison.Ordinal);
        var ungrouped = flat.IndexOf("Scrum, Mentoring", StringComparison.Ordinal);
        var languages = flat.IndexOf("Languages: Native in Malay; Professional working in English", StringComparison.Ordinal);
        Assert.True(backend >= 0 && cloud > backend && ungrouped > cloud && languages > ungrouped, flat);
    }

    [Fact]
    public void Achievements_shows_each_hackathon_once_then_every_other_achievement_even_one_claude_left_out()
    {
        var profile = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha Rahman" },
            Projects =
            [
                new ProjectEntry { Name = "LedgerLite", Description = "A small ledger library." },
                new ProjectEntry { Name = "Impact Hack (Top 10 Finalist, 2023)", Description = "Built a prepaid card prototype." },
            ],
            Achievements = ["Impact Hack: Top 10 Finalist 2023", "Speaker at .NET Conf Malaysia 2023", "Yayasan Example scholarship recipient"],
        };
        var content = new TailoredContent("", [], [], [new TailoredProject(1, "Built a prepaid card prototype.")], [], [1]);

        var text = Text(renderer.Render(TailoredResumeBuilder.Build(content, profile)));
        var flat = Flat(text);

        Assert.Single(Regex.Matches(flat, "Impact Hack"));
        Assert.DoesNotContain("(", flat);
        Assert.Equal(-1, HeadingIndex(text, "HACKATHONS"));
        var projects = HeadingIndex(text, "PROJECTS");
        var achievements = HeadingIndex(text, "ACHIEVEMENTS");
        Assert.True(projects >= 0 && achievements > projects);
        Assert.True(text.IndexOf("LedgerLite", StringComparison.Ordinal) is var ledger && ledger > projects && ledger < achievements);
        var hack = flat.IndexOf("Impact Hack Top 10 Finalist 2023", StringComparison.Ordinal);
        var speaker = flat.IndexOf("Speaker at .NET Conf Malaysia 2023", StringComparison.Ordinal);
        var scholarship = flat.IndexOf("Yayasan Example scholarship recipient", StringComparison.Ordinal);
        Assert.True(hack >= 0 && speaker > hack && scholarship > speaker, flat);
    }

    [Fact]
    public void Projects_list_work_ones_first_under_their_company_then_personal_ones()
    {
        var profile = new ProfileData
        {
            Contact = new ContactInfo { FullName = "Aisha Rahman" },
            Projects =
            [
                new ProjectEntry { Name = "LedgerLite", Description = "A small ledger library." },
                new ProjectEntry { Name = "Logistic Portal", Organization = "Acme Sdn Bhd", Description = "A freight booking portal." },
            ],
        };
        var content = new TailoredContent("", [], [], [new TailoredProject(0, "A small ledger library.")], [], []);

        var flat = Flat(Text(renderer.Render(TailoredResumeBuilder.Build(content, profile))));

        var portal = flat.IndexOf("Logistic Portal Acme Sdn Bhd • A freight booking portal.", StringComparison.Ordinal);
        var ledger = flat.IndexOf("LedgerLite Personal project • A small ledger library.", StringComparison.Ordinal);
        Assert.True(portal >= 0 && ledger > portal, flat);
    }

    [Fact]
    public void A_typical_resume_is_one_page()
    {
        Assert.Equal(1, PageCount(renderer.Render(Typical())));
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
    public void Activities_have_their_own_heading_and_nested_details_without_achievements()
    {
        var resume = Typical() with
        {
            Projects = [], Achievements = [],
            Activities = ["[b]Participant[/b] | App competition\nBuilt a prototype\nPresented a demo", "Attendee | Webinar"],
        };
        var flat = Flat(Text(renderer.Render(resume)));
        Assert.DoesNotContain("ACHIEVEMENTS", flat);
        Assert.Contains("COMPETITIONS & PROFESSIONAL ACTIVITIES", flat);
        Assert.Matches(@"•\s*Participant \| App competition\s*○\s*Built a prototype\s*○\s*Presented a demo\s*•\s*Attendee", flat);
    }

    [Fact]
    public void Empty_sections_leave_no_heading()
    {
        var resume = Typical() with { Projects = [], Certifications = [], Achievements = [] };

        var text = Text(renderer.Render(resume));

        Assert.True(HeadingIndex(text, "WORK EXPERIENCE") >= 0);
        Assert.Equal(-1, HeadingIndex(text, "PROJECTS"));
        Assert.Equal(-1, HeadingIndex(text, "ACHIEVEMENTS"));
        Assert.Equal(-1, HeadingIndex(text, "CERTIFICATIONS"));
        Assert.DoesNotContain("COMPETITIONS & PROFESSIONAL ACTIVITIES", Flat(text));
    }

    [Fact]
    public void A_cover_letter_is_one_page_with_the_header_date_greeting_paragraphs_and_sign_off_in_order()
    {
        var words = string.Join(" ", Enumerable.Repeat("payments", 64));
        string[] paragraphs = [$"I am applying for the Backend Developer role at Acme. {words}", $"At Initech I built a payments API. {words}", $"Thank you for your time. {words}"];
        var letter = new CoverLetter(Typical().Contact, paragraphs);

        var pdf = renderer.RenderCoverLetter(letter, new DateOnly(2026, 12, 8));

        Assert.Equal(1, PageCount(pdf));
        var flat = Flat(Text(pdf));
        string[] expected =
        [
            "Aisha Rahman", "12 Jalan Example, Kuala Lumpur", "+60 12-345 6789 – aisha@example.com", "8 December 2026",
            "Dear Hiring Manager,", .. paragraphs, "Sincerely, Aisha Rahman",
        ];
        Assert.All(expected, part => Assert.Contains(part, flat));
        var positions = expected.Select(part => flat.IndexOf(part, StringComparison.Ordinal)).ToList();
        Assert.Equal(positions.Order(), positions);
    }

    public static ResumeDocument Typical() => new(
        new ContactInfo
        {
            FullName = "Aisha Rahman",
            Email = "aisha@example.com",
            Phone = "+60 12-345 6789",
            Location = "12 Jalan Example, Kuala Lumpur",
            LinkedInUrl = "linkedin.com/in/aisha",
        },
        "Backend engineer with eight years building payment and settlement systems on .NET for banks and fintechs. " +
        "Ships APIs that handle millions of requests a day and supports them from design through production.",
        [
            new SkillGroup("Backend", ["C#", ".NET", "ASP.NET Core", "Entity Framework Core", "RESTful API design"]),
            new SkillGroup("Frontend", ["React", "TypeScript"]),
            new SkillGroup("Data & Cloud", ["PostgreSQL", "SQL Server", "Azure Service Bus", "Azure App Service"]),
            new SkillGroup("DevOps & Tools", ["Git", "Docker", "GitHub Actions"]),
            new SkillGroup("", ["Scrum", "Mentoring"]),
        ],
        [
            new ResumeRole("Senior Software Engineer", "Acme Sdn Bhd", "Kuala Lumpur", "2021-03", "Present",
            [
                "Built a payments API in ASP.NET Core serving 2 million requests a day across four markets and three card schemes.",
                "Led a team of four engineers through the move from a monolith to services, with no downtime for merchants.",
                "Cut settlement reconciliation from six hours to twenty minutes by moving batch jobs onto Azure Service Bus.",
                "Introduced contract tests between services, which halved integration defects found in user acceptance testing.",
                "Ran on-call for the payments platform and wrote the runbooks the support team now uses.",
            ]),
            new ResumeRole("Software Engineer", "Globex Berhad", "Petaling Jaya", "2018-01", "2021-02",
            [
                "Moved nightly batch jobs to a queue, cutting settlement time from hours to minutes.",
                "Wrote the reconciliation service that matches bank statements to ledger entries.",
                "Built internal React dashboards for the finance team to track failed transfers.",
            ]),
            new ResumeRole("Junior Developer", "Initech", "Cyberjaya", "2016-06", "2017-12",
                ["Maintained the internal reporting site and its SQL Server reports."]),
        ],
        [
            new ResumeProject("Impact Hack (Top 10 Finalist, 2023)", "", "Built a React prototype for a prepaid card that simplifies expense claims.", ["React"], ""),
            new ResumeProject("LedgerLite", "", "A small double-entry ledger library for .NET.", ["C#", "PostgreSQL"], "github.com/aisha/ledgerlite"),
        ],
        [
            new EducationEntry
            {
                Institution = "Universiti Malaya", Qualification = "BSc Computer Science", StartDate = "2012", EndDate = "2016",
                Details = "CGPA: 3.60/4.00; Course Highlights: Distributed Systems, Databases, Algorithms",
            },
            new EducationEntry { Institution = "Kolej Matrikulasi", Qualification = "Matriculation in Science", StartDate = "2011", EndDate = "2012", Details = "CGPA: 3.90/4.00" },
        ],
        ["Azure Developer Associate"],
        ["Speaker at .NET Conf Malaysia 2023"],
        [new LanguageEntry { Language = "Malay", Level = "Native" }, new LanguageEntry { Language = "English", Level = "Professional working" }]);

    private static int HeadingIndex(string text, string heading) =>
        Regex.Match(text, $"(?m)^{Regex.Escape(heading)}\\s*$") is { Success: true } match ? match.Index : -1;

    private static string Text(byte[] pdf) => PdfText.Extract(pdf);

    private static string Flat(string text) => Whitespace().Replace(text, " ");

    private static int PageCount(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
