using LeaveNow.Core.Jobs;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Tailoring;

namespace LeaveNow.Infrastructure.Tests.Tailoring;

public class FixtureResumeTailorTests
{
    [Fact]
    public async Task Copies_the_whole_profile_writes_a_short_cover_letter_and_passes_verification()
    {
        var profile = ClaudeResumeTailorTests.Profile;
        var tailor = new FixtureResumeTailor();
        var job = new JobPosting { ExternalId = "1", Title = "Dev", Company = "Acme", Url = "https://jobs.example/1" };

        var content = await tailor.TailorAsync(job, profile, null, [], [], CancellationToken.None);
        var resume = TailoredResumeBuilder.Build(content, profile);

        Assert.Equal(profile.Skills.Select(s => s.Name), resume.Skills.SelectMany(g => g.Skills));
        Assert.Equal(profile.Roles[0].Bullets, resume.Roles.Single().Bullets);
        Assert.Equal(["AWS SAA"], resume.Certifications);
        var letter = CoverLetter.From(content, profile.Contact)!;
        Assert.Equal(3, letter.Paragraphs.Count);
        Assert.Contains("Dev role at Acme", letter.Paragraphs[0]);
        Assert.Empty(await tailor.VerifyAsync(content, profile, CancellationToken.None));
    }
}
