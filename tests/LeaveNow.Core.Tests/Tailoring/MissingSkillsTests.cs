using LeaveNow.Core.Profiles;
using LeaveNow.Core.Tailoring;

namespace LeaveNow.Core.Tests.Tailoring;

public class MissingSkillsTests
{
    private static readonly ProfileData Profile = new()
    {
        Skills = [new Skill("Jira"), new Skill("SOAP web services (EU TRACES API)"), new Skill("Claude Code"), new Skill("C#")],
    };

    [Theory]
    [InlineData("Jira")]
    [InlineData("jira")]
    [InlineData("Claude Code experience")]
    [InlineData("EU TRACES API")]
    [InlineData("C#")]
    public void A_skill_the_profile_now_names_is_no_longer_missing(string missing)
    {
        Assert.Empty(MissingSkills.StillMissing([missing], Profile));
    }

    [Fact]
    public void A_partly_covered_entry_keeps_only_its_uncovered_parts()
    {
        Assert.Equal(["Rider, Confluence"], MissingSkills.StillMissing(["Rider, Jira and Confluence"], Profile));
    }

    [Fact]
    public void An_uncovered_entry_stays_as_written_and_blanks_are_dropped()
    {
        Assert.Equal(["HR product knowledge", "C++"], MissingSkills.StillMissing(["HR product knowledge", " ", "C++"], Profile));
    }

    [Fact]
    public void A_word_inside_another_word_doesnt_count()
    {
        Assert.Equal(["Jirafication"], MissingSkills.StillMissing(["Jirafication"], Profile));
    }
}
