using System.Text.Json;
using LeaveNow.Core.Profiles;

namespace LeaveNow.Core.Tests.Profiles;

public class ProfileMergeTests
{
    [Fact]
    public void Activity_import_adds_only_new_details_and_keeps_user_emphasis()
    {
        var saved = new ProfileData { Activities = ["[b]Webinar[/b]\nHosted by Academy"] };
        var upload = new ProfileData { Activities = ["Webinar\nHosted by Academy\nNetworking", "App competition"] };
        var merged = ProfileMerge.Merge(saved, upload).Profile;
        Assert.Equal(["[b]Webinar[/b]\nHosted by Academy\nNetworking", "App competition"], merged.Activities);
        Assert.Empty(merged.Achievements);
        Assert.Empty(ProfileMerge.Merge(merged, upload).Added);
    }

    [Fact]
    public void Import_fills_missing_cgpa_and_preserves_the_saved_precision()
    {
        var school = new EducationEntry { Institution = "University", Qualification = "Bachelor of Engineering (Honours)" };
        ProfileData WithGrade(string grade) => new() { Education = [school with { Cgpa = grade }] };
        var result = ProfileMerge.Merge(WithGrade(""), WithGrade("3.8027"));
        Assert.Equal("3.8027", result.Profile.Education.Single().Cgpa);
        Assert.Equal("3.8027", ProfileMerge.Merge(result.Profile, WithGrade("3.80")).Profile.Education.Single().Cgpa);
    }

    [Fact]
    public void Reimport_adds_only_missing_courses_without_replacing_contact_links()
    {
        var saved = new ProfileData
        {
            Contact = new ContactInfo { GitHubUrl = "github.com/saved" },
            Certifications = ["Cloud Basics", "Networking\nRouting"],
        };
        var upload = new ProfileData
        {
            Contact = new ContactInfo { GitHubUrl = "github.com/other" },
            Certifications = ["Cloud Basics\nStorage", "Networking\nRouting\nSwitching"],
        };
        var result = ProfileMerge.Merge(saved, upload);
        Assert.Equal(["Cloud Basics\nStorage", "Networking\nRouting\nSwitching"], result.Profile.Certifications);
        Assert.Equal("github.com/saved", result.Profile.Contact.GitHubUrl);
        Assert.Empty(ProfileMerge.Merge(result.Profile, upload).Added);
        Assert.Equal("github.com/other", ProfileMerge.Merge(new ProfileData(), upload).Profile.Contact.GitHubUrl);
    }

    private static readonly ProfileData Edited = new()
    {
        Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com", Phone = "" },
        Summary = "My own words",
        Skills = [new Skill("C#", 6, SkillLevel.Expert), new Skill("React")],
        Roles =
        [
            new WorkRole
            {
                Title = "Senior Software Engineer", Company = "Acme Sdn Bhd", StartDate = "2021-03", EndDate = "Present",
                Bullets = ["Built a payments API, edited by me"],
            },
        ],
        Languages = [new LanguageEntry { Language = "Malay", Level = "Native" }],
        OtherFacts = "Volunteer coach",
    };

    private static readonly ProfileData Parsed = new()
    {
        Contact = new ContactInfo { FullName = "AISHA R.", Email = "other@example.com", Phone = "+60 12-345 6789" },
        Summary = "Resume summary",
        Skills = [new Skill("c#", 3, SkillLevel.Working), new Skill(" react "), new Skill("Go", 1)],
        Roles =
        [
            new WorkRole
            {
                Title = "senior  software engineer", Company = "ACME Sdn. Bhd.", StartDate = "2020-01", EndDate = "2024-01",
                Bullets = ["Built a payments API, edited by me", "Led a team of four engineers"],
            },
            new WorkRole { Title = "Developer", Company = "Beta Corp", StartDate = "2018-01", EndDate = "2021-02", Bullets = ["Wrote tests"] },
        ],
        Languages = [new LanguageEntry { Language = "malay", Level = "Fluent" }, new LanguageEntry { Language = "English", Level = "Fluent" }],
    };

    [Fact]
    public void Keeps_every_edited_value_and_adds_only_what_is_new()
    {
        var (merged, added) = ProfileMerge.Merge(Edited, Parsed);

        Assert.Equal("Aisha Rahman", merged.Contact.FullName);
        Assert.Equal("aisha@example.com", merged.Contact.Email);
        Assert.Equal("+60 12-345 6789", merged.Contact.Phone);
        Assert.Equal("My own words", merged.Summary);
        Assert.Equal("Volunteer coach", merged.OtherFacts);

        Assert.Equal([new Skill("C#", 6, SkillLevel.Expert), new Skill("React"), new Skill("Go", 1)], merged.Skills);

        Assert.Equal(2, merged.Roles.Count);
        var matched = merged.Roles[0];
        Assert.Equal("Senior Software Engineer", matched.Title);
        Assert.Equal("2021-03", matched.StartDate);
        Assert.Equal("Present", matched.EndDate);
        Assert.Equal(["Built a payments API, edited by me", "Led a team of four engineers"], matched.Bullets);
        Assert.Equal("Beta Corp", merged.Roles[1].Company);

        Assert.Equal(["Malay", "English"], merged.Languages.Select(l => l.Language));
        Assert.Equal("Native", merged.Languages[0].Level);

        Assert.Contains("Skill: Go", added);
        Assert.Contains("Role: Developer at Beta Corp", added);
        Assert.Contains("Bullet in Senior Software Engineer at Acme Sdn Bhd: Led a team of four engineers", added);
        Assert.Contains("Phone: +60 12-345 6789", added);
        Assert.DoesNotContain(added, line => line.Contains("React"));
    }

    [Fact]
    public void Merging_the_same_resume_twice_adds_nothing_the_second_time()
    {
        var once = ProfileMerge.Merge(Edited, Parsed).Profile;

        var (twice, added) = ProfileMerge.Merge(once, Parsed);

        Assert.Empty(added);
        Assert.Equal(JsonSerializer.Serialize(once), JsonSerializer.Serialize(twice));
    }

    [Fact]
    public void A_matched_skill_takes_the_parsed_group_only_when_it_has_none()
    {
        var mine = new ProfileData { Skills = [new Skill("C#", 6, SkillLevel.Expert, "Languages I like"), new Skill("React")] };
        var parsed = new ProfileData { Skills = [new Skill("c#", Group: "Backend"), new Skill("react", Group: "Frontend")] };

        var (merged, _) = ProfileMerge.Merge(mine, parsed);

        Assert.Equal([new Skill("C#", 6, SkillLevel.Expert, "Languages I like"), new Skill("React", Group: "Frontend")], merged.Skills);
    }

    [Fact]
    public void A_stored_skill_without_a_group_loads_with_an_empty_group_and_saves_one()
    {
        var skill = JsonSerializer.Deserialize<Skill>("""{"name":"C#","years":6,"level":"Expert"}""");

        Assert.Equal(new Skill("C#", 6, SkillLevel.Expert), skill);
        Assert.Equal(
            """{"name":"C#","years":6,"level":"Expert","group":"Backend"}""",
            JsonSerializer.Serialize(new Skill("C#", 6, SkillLevel.Expert, "Backend")));
    }

    [Fact]
    public void An_empty_profile_takes_the_whole_resume()
    {
        var (merged, _) = ProfileMerge.Merge(new ProfileData(), Parsed);

        Assert.Equal("AISHA R.", merged.Contact.FullName);
        Assert.Equal(3, merged.Skills.Count);
        Assert.Equal(2, merged.Roles.Count);
    }
}
