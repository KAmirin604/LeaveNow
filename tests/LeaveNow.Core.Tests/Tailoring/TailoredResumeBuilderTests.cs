using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;

namespace LeaveNow.Core.Tests.Tailoring;

public class TailoredResumeBuilderTests
{
    [Fact]
    public void Project_points_retain_their_levels_even_if_the_rewrite_drops_markers_or_lines()
    {
        const string original = "First\nLegacy detail\n• Second\n○ Detail";
        var profile = Profile with { Projects = [Profile.Projects[0] with { Description = original }] };
        var content = Content() with { Projects = [new TailoredProject(0, "A\nB\nC\nD")] };
        Assert.Equal("A\n○ B\n• C\n○ D", TailoredResumeBuilder.Build(content, profile).Projects.Single().Description);
        var collapsed = content with { Projects = [new TailoredProject(0, "One line")] };
        Assert.Equal(original, TailoredResumeBuilder.Build(collapsed, profile).Projects.Single().Description);
    }

    [Fact]
    public void Keeps_user_formats_and_headings_when_the_model_forgets_and_accepts_new_emphasis()
    {
        var profile = Profile with
        {
            Summary = "Engineer using [b]C#[/b]",
            Roles = [Profile.Roles[0] with { Bullets = ["Used [u]SQL[/u]", "[i]Led team[/i]"] }],
            Projects = [Profile.Projects[0] with { Subheading = "Academic", Description = "Built [b]app[/b]\n○ Used SQL" }],
            Activities = ["[b]Participant[/b] | App competition\nDeveloped a prototype", "Attendee | Webinar"],
            Achievements = ["## Awards", "[i]Winner[/i]"],
        };
        var content = Content() with
        {
            Roles = [new TailoredRole(0, [new TailoredBullet("Used SQL", [0])])],
            Projects = [new TailoredProject(0, "Built app\nUsed [b]SQL[/b]")],
        };
        var resume = TailoredResumeBuilder.Build(content, profile);
        Assert.Equal(profile.Summary, resume.Summary);
        Assert.Equal(profile.Roles[0].Bullets, resume.Roles.Single().Bullets);
        var omitted = TailoredResumeBuilder.Build(content with { Roles = [] }, profile);
        Assert.Equal(profile.Roles[0].Bullets, omitted.Roles.Single().Bullets);
        Assert.Empty(omitted.Shortened());
        Assert.Equal("Academic", resume.Projects.Single().Subheading);
        Assert.Equal("Built [b]app[/b]\n○ Used [b]SQL[/b]", resume.Projects.Single().Description);
        Assert.Equal(profile.Achievements, resume.Achievements);
        Assert.Equal(profile.Activities, resume.Activities);
        Assert.All(TailoredResumeBuilder.Claims(content, profile), c => Assert.DoesNotContain("[b]", c.Text));
    }

    private static readonly ProfileData Profile = new()
    {
        Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com", Phone = "+60 12-345 6789" },
        Skills = [new Skill("C#", 6, SkillLevel.Expert), new Skill("PostgreSQL"), new Skill("React")],
        Roles =
        [
            new WorkRole
            {
                Title = "Software Engineer", Company = "Beta Corp", StartDate = "2017-01", EndDate = "2021-02",
                Bullets = ["Wrote integration tests", "Moved builds to GitHub Actions"],
            },
            new WorkRole
            {
                Title = "Senior Software Engineer", Company = "Acme Sdn Bhd", StartDate = "2021-03", EndDate = "Present",
                Bullets = ["Built a payments API in ASP.NET Core", "Led a team of four engineers"],
            },
        ],
        Education = [new EducationEntry { Institution = "Universiti Malaya", Qualification = "BSc Computer Science", EndDate = "2016" }],
        Projects = [new ProjectEntry { Name = "LeaveNow", Description = "A job hunting app", Technologies = ["C#"], Url = "https://example.com/leavenow" }],
        Certifications = ["AWS SAA", "CKA"],
        Achievements = ["Asian Games esports"],
        Languages = [new LanguageEntry { Language = "Malay", Level = "Native" }],
    };

    private static TailoredContent Content() => new(
        Summary: "Backend engineer focused on payments.",
        Skills: ["postgresql", "C#", "Kubernetes", "C#"],
        Roles:
        [
            new TailoredRole(0, [new TailoredBullet("Wrote integration tests for the release pipeline", [0])]),
            new TailoredRole(1, [new TailoredBullet("Built and led the payments API team", [0, 1])]),
        ],
        Projects: [new TailoredProject(0, "A job hunting app that tailors resumes")],
        Certifications: [1],
        Achievements: []);

    [Fact]
    public void Copies_hard_facts_from_the_profile_and_only_known_skills()
    {
        var resume = TailoredResumeBuilder.Build(Content(), Profile);

        Assert.Equal(Profile.Contact, resume.Contact);
        Assert.Equal(["PostgreSQL", "C#"], resume.Skills.SelectMany(g => g.Skills));
        Assert.Equal(["Acme Sdn Bhd", "Beta Corp"], resume.Roles.Select(r => r.Company));
        var newest = resume.Roles[0];
        Assert.Equal(("Senior Software Engineer", "2021-03", "Present"), (newest.Title, newest.StartDate, newest.EndDate));
        Assert.Equal(["Built and led the payments API team"], newest.Bullets);
        Assert.Equal(Profile.Education, resume.Education);
        Assert.Equal(Profile.Languages, resume.Languages);
        Assert.Equal(["CKA"], resume.Certifications);
        Assert.Equal(["Asian Games esports"], resume.Achievements);
        var project = Assert.Single(resume.Projects);
        Assert.Equal(("LeaveNow", "https://example.com/leavenow"), (project.Name, project.Url));
        Assert.Equal("A job hunting app that tailors resumes", project.Description);
    }

    [Fact]
    public void Groups_skills_in_profile_group_order_with_tailored_order_inside_and_ungrouped_last()
    {
        var profile = Profile with
        {
            Skills =
            [
                new Skill("C#", Group: "Backend"), new Skill("React", Group: "Frontend"), new Skill("Git"),
                new Skill("SQL Server", Group: "backend "), new Skill("Vue", Group: "Frontend"),
            ],
        };
        var content = Content() with { Skills = ["Git", "Vue", "SQL Server", "React", "C#"] };

        var resume = TailoredResumeBuilder.Build(content, profile);

        Assert.Equal(["Backend", "Frontend", ""], resume.Skills.Select(g => g.Name));
        Assert.Equal(["SQL Server", "C#"], resume.Skills[0].Skills);
        Assert.Equal(["Vue", "React"], resume.Skills[1].Skills);
        Assert.Equal(["Git"], resume.Skills[2].Skills);
    }

    [Fact]
    public void Leaves_out_an_achievement_that_repeats_a_chosen_project()
    {
        var profile = Profile with
        {
            Projects =
            [
                new ProjectEntry { Name = "Impact Hack (Top 10 Finalist, 2023)", Description = "A prepaid card prototype" },
                new ProjectEntry { Name = "Can You Hack It (1st Place, 2022)", Description = "A banking prototype" },
            ],
            Achievements = ["Impact Hack: Top 10 Finalist 2023", "Can You Hack It: 1st Place 2022", "Asian Games esports"],
        };
        var content = Content() with { Projects = [new TailoredProject(0, "A prepaid card prototype")], Achievements = [] };

        var resume = TailoredResumeBuilder.Build(content, profile);

        Assert.Equal(["Asian Games esports"], resume.Achievements);
        Assert.Equal(("Impact Hack", "Top 10 Finalist", "2023"), (resume.Projects[0].Title, resume.Projects[0].Subtitle, resume.Projects[0].Year));
    }

    [Fact]
    public void Every_profile_project_appears_and_one_claude_left_out_keeps_its_profile_description()
    {
        var profile = Profile with
        {
            Projects =
            [
                new ProjectEntry { Name = "LeaveNow", Description = "A job hunting app" },
                new ProjectEntry { Name = "Can You Hack It (1st Place, 2022)", Description = "A banking prototype " },
            ],
        };
        var content = Content() with { Projects = [new TailoredProject(0, "A job hunting app that tailors resumes")] };

        var resume = TailoredResumeBuilder.Build(content, profile);

        Assert.Equal(
            [("LeaveNow", "A job hunting app that tailors resumes", false), ("Can You Hack It", "A banking prototype", true)],
            resume.Projects.Select(p => (p.Title, p.Description, p.IsHackathon)));
    }

    [Fact]
    public void Work_projects_come_before_personal_ones_and_keep_their_company()
    {
        var profile = Profile with
        {
            Projects =
            [
                new ProjectEntry { Name = "LeaveNow", Description = "A job hunting app" },
                new ProjectEntry { Name = "Logistic Portal", Organization = " Acme Sdn Bhd ", Description = "A booking portal" },
                new ProjectEntry { Name = "LedgerLite", Description = "A ledger library" },
                new ProjectEntry { Name = "HR Requisition", Organization = "Acme Sdn Bhd", Description = "An onboarding workflow" },
            ],
        };
        var content = Content() with { Projects = [new TailoredProject(2, "A small ledger library"), new TailoredProject(1, "A freight booking portal")] };

        var resume = TailoredResumeBuilder.Build(content, profile);

        Assert.Equal(
            [("Logistic Portal", "Acme Sdn Bhd"), ("HR Requisition", "Acme Sdn Bhd"), ("LedgerLite", ""), ("LeaveNow", "")],
            resume.Projects.Select(p => (p.Name, p.Organization)));
    }

    [Fact]
    public void A_project_claim_says_whether_it_was_work_or_personal()
    {
        var profile = Profile with
        {
            Projects =
            [
                new ProjectEntry { Name = "LeaveNow", Description = "A job hunting app" },
                new ProjectEntry { Name = "Logistic Portal", Organization = "Acme Sdn Bhd", Description = "A booking portal" },
            ],
        };
        var content = Content() with { Projects = [new TailoredProject(0, "A job app"), new TailoredProject(1, "A freight portal")] };

        var claims = TailoredResumeBuilder.Claims(content, profile);

        Assert.Contains("Personal project", Assert.Single(claims, c => c.Text == "A job app").Facts);
        Assert.Contains("Delivered at work for Acme Sdn Bhd", Assert.Single(claims, c => c.Text == "A freight portal").Facts);
    }

    [Theory]
    [InlineData("LeaveNow", "LeaveNow", "", "")]
    [InlineData("Hackathon (2022)", "Hackathon", "", "2022")]
    [InlineData("Ledger (open source)", "Ledger", "open source", "")]
    [InlineData("Hack (Best Design, Finalist, 2021)", "Hack", "Best Design, Finalist", "2021")]
    public void A_project_name_splits_into_title_subtitle_and_year(string name, string title, string subtitle, string year)
    {
        var project = new ResumeProject(name, "", "", [], "");

        Assert.Equal((title, subtitle, year), (project.Title, project.Subtitle, project.Year));
    }

    [Fact]
    public void Refuses_a_role_index_outside_the_profile()
    {
        var content = Content() with { Roles = [new TailoredRole(2, [new TailoredBullet("Invented role", [0])])] };

        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(content, Profile));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void Refuses_a_bullet_citation_outside_the_role(int source)
    {
        var content = Content() with { Roles = [new TailoredRole(1, [new TailoredBullet("Did a thing", [source])])] };

        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(content, Profile));
    }

    [Fact]
    public void Refuses_a_bullet_that_cites_nothing()
    {
        var content = Content() with { Roles = [new TailoredRole(1, [new TailoredBullet("Won a Nobel prize", [])])] };

        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(content, Profile));
    }

    [Fact]
    public void Refuses_out_of_range_projects_certifications_and_achievements()
    {
        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(Content() with { Projects = [new TailoredProject(1, "x")] }, Profile));
        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(Content() with { Certifications = [2] }, Profile));
        Assert.Throws<TailoringException>(() => TailoredResumeBuilder.Build(Content() with { Achievements = [1] }, Profile));
    }

    [Fact]
    public void Each_claim_carries_the_profile_facts_it_cites()
    {
        var claims = TailoredResumeBuilder.Claims(Content(), Profile);

        var bullet = Assert.Single(claims, c => c.Text == "Built and led the payments API team");
        Assert.Contains("Built a payments API in ASP.NET Core", bullet.Facts);
        Assert.Contains("Led a team of four engineers", bullet.Facts);
        Assert.DoesNotContain("Wrote integration tests", bullet.Facts);
        Assert.Contains(claims, c => c.Text == "Backend engineer focused on payments.");
        Assert.Contains(claims, c => c.Text == "A job hunting app that tailors resumes" && c.Facts.Contains("A job hunting app"));
    }

    private const string Body = "I want the Backend Developer role at Initech.\r\n\r\nI built a payments API\n  in ASP.NET Core.\n \nThank you.";

    [Fact]
    public void Each_cover_letter_paragraph_is_a_claim_checked_against_the_whole_profile()
    {
        var claims = TailoredResumeBuilder.Claims(Content() with { CoverLetter = Body }, Profile);

        var paragraphs = claims.Where(c => c.Facts.Any(f => f.Contains("Cover letter paragraph"))).Select(c => c.Text);
        Assert.Equal(["I want the Backend Developer role at Initech.", "I built a payments API in ASP.NET Core.", "Thank you."], paragraphs);
        Assert.Equal(TailoredResumeBuilder.Claims(Content(), Profile).Count + 3, claims.Count);
    }

    [Fact]
    public void The_cover_letter_wraps_the_paragraphs_in_a_greeting_and_the_profiles_name()
    {
        Assert.Null(CoverLetter.From(Content(), Profile.Contact));
        Assert.Null(CoverLetter.From(Content() with { CoverLetter = " \n\n " }, Profile.Contact));

        var letter = CoverLetter.From(Content() with { CoverLetter = Body }, Profile.Contact)!;

        Assert.Equal(Profile.Contact, letter.Contact);
        Assert.Equal(
            "Dear Hiring Manager,\n\nI want the Backend Developer role at Initech.\n\nI built a payments API in ASP.NET Core.\n\nThank you.\n\nSincerely,\nAisha Rahman",
            letter.ToText());
    }

    [Fact]
    public void Shortening_cuts_the_oldest_roles_extra_bullets_first()
    {
        var resume = new ResumeDocument(
            new ContactInfo(), "", [],
            [
                new ResumeRole("New", "A", "", "2022-01", "Present", ["n1", "n2", "n3"]),
                new ResumeRole("Old", "B", "", "2015-01", "2018-01", ["o1", "o2", "o3"]),
                new ResumeRole("Mid", "C", "", "2018-02", "2021-12", ["m1", "m2"]),
            ],
            [], [], [], [], []);

        var steps = resume.Shortened().ToList();

        Assert.Equal(["o1"], steps[0].Roles[1].Bullets);
        Assert.Equal(["n1", "n2", "n3"], steps[0].Roles[0].Bullets);
        Assert.Equal(["m1"], steps[1].Roles[2].Bullets);
        Assert.Equal(["n1"], steps[2].Roles[0].Bullets);
        Assert.Empty(steps[3].Roles[1].Bullets);
        Assert.Equal(6, steps.Count);
        Assert.Equal(["n1", "n2", "n3"], resume.Roles[0].Bullets);
    }
}
