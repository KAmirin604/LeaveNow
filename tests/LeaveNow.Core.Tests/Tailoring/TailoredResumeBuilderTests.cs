using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;

namespace LeaveNow.Core.Tests.Tailoring;

public class TailoredResumeBuilderTests
{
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
        Assert.Equal(["PostgreSQL", "C#"], resume.Skills);
        Assert.Equal(["Acme Sdn Bhd", "Beta Corp"], resume.Roles.Select(r => r.Company));
        var newest = resume.Roles[0];
        Assert.Equal(("Senior Software Engineer", "2021-03", "Present"), (newest.Title, newest.StartDate, newest.EndDate));
        Assert.Equal(["Built and led the payments API team"], newest.Bullets);
        Assert.Equal(Profile.Education, resume.Education);
        Assert.Equal(Profile.Languages, resume.Languages);
        Assert.Equal(["CKA"], resume.Certifications);
        Assert.Empty(resume.Achievements);
        var project = Assert.Single(resume.Projects);
        Assert.Equal(("LeaveNow", "https://example.com/leavenow"), (project.Name, project.Url));
        Assert.Equal("A job hunting app that tailors resumes", project.Description);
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
