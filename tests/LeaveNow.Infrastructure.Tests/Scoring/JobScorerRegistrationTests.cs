using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LeaveNow.Infrastructure.Tests.Scoring;

public class JobScorerRegistrationTests
{
    private static T Resolve<T>(Dictionary<string, string?> settings) where T : notnull
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
        return provider.GetRequiredService<T>();
    }

    [Fact]
    public void Without_a_fixture_file_claude_scores_jobs_and_tailors_resumes()
    {
        Assert.IsType<ClaudeJobScorer>(Resolve<IJobScorer>([]));
        Assert.IsType<ClaudeResumeTailor>(Resolve<IResumeTailor>([]));
    }

    [Fact]
    public async Task With_a_fixture_file_recorded_scores_and_a_copying_tailor_replace_claude()
    {
        var path = Path.Combine(Path.GetTempPath(), $"leavenow-scores-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "Backend Developer": {
                "quick": 85,
                "full": { "breakdown": { "skills": 90, "seniority": 80, "domain": 70, "locationSalary": 80 }, "topMatches": ["C#"], "missingSkills": ["Go"] }
              },
              "Data Analyst": { "quick": 30 }
            }
            """);
        try
        {
            var scorer = Assert.IsType<FixtureJobScorer>(Resolve<IJobScorer>(new() { ["Claude:FixtureFile"] = path }));
            Assert.IsType<FixtureResumeTailor>(Resolve<IResumeTailor>(new() { ["Claude:FixtureFile"] = path }));

            var backend = new JobPosting { ExternalId = "1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1" };
            var analyst = new JobPosting { ExternalId = "2", Title = "Data Analyst", Company = "Acme", Url = "https://jobs.example/2" };
            var full = await scorer.FullScoreAsync(backend, new ProfileData(), new JobPreferences(), CancellationToken.None);
            var quick = await scorer.QuickScoreAsync(analyst, new ProfileData(), new JobPreferences(), CancellationToken.None);

            // 0.40 * 90 + 0.25 * 80 + 0.15 * 70 + 0.20 * 80 = 36 + 20 + 10.5 + 16 = 82.5
            Assert.Equal(83, full.Total);
            Assert.Equal(["C#"], full.TopMatches);
            Assert.Equal(new QuickScore(30, FixtureJobScorer.Model), quick);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
