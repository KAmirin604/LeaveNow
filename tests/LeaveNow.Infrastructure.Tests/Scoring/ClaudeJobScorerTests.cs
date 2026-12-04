using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Scoring;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Scoring;

public class ClaudeJobScorerTests
{
    private const string FullReply = """
        {
          "skills": 85, "seniority": 70, "domain": 60, "locationSalary": 90,
          "topMatches": ["5 years of C# and .NET", "Built REST APIs", "Based in Kuala Lumpur"],
          "missingSkills": ["Kubernetes", "Go"]
        }
        """;

    private static readonly JobPosting Job = new()
    {
        ExternalId = "li-1",
        Title = "Backend Developer",
        Company = "Acme Sdn Bhd",
        Location = "Kuala Lumpur",
        Url = "https://jobs.example/1",
        SalaryText = "RM 9,000 - 11,000 per month",
        Description = "Build and run REST APIs in C# and .NET. Kubernetes a plus.",
    };

    private static readonly ProfileData Profile = new()
    {
        Contact = new ContactInfo { FullName = "Aisha Rahman", Email = "aisha@example.com", Location = "Kuala Lumpur" },
        Skills = [new Skill("C#", 6, SkillLevel.Expert), new Skill(".NET"), new Skill("PostgreSQL")],
        Roles = [new WorkRole { Title = "Senior Software Engineer", Company = "Initech", StartDate = "2021-03", EndDate = "Present" }],
    };

    private static ClaudeJobScorer Scorer(FakeClaudeJsonClient claude) =>
        new(claude, MsOptions.Create(new ClaudeOptions { ScreeningModel = "test-screening-model", WritingModel = "test-writing-model" }));

    private static Task<QuickScore> QuickAsync(FakeClaudeJsonClient claude) =>
        Scorer(claude).QuickScoreAsync(Job, Profile, new JobPreferences(), CancellationToken.None);

    private static Task<FullScore> FullAsync(FakeClaudeJsonClient claude) =>
        Scorer(claude).FullScoreAsync(Job, Profile, new JobPreferences(), CancellationToken.None);

    [Fact]
    public async Task The_quick_score_uses_the_screening_model_and_sends_the_job_and_profile()
    {
        var claude = new FakeClaudeJsonClient("""{ "score": 64 }""");

        var quick = await QuickAsync(claude);

        Assert.Equal(new QuickScore(64, "test-screening-model"), quick);
        var request = Assert.Single(claude.Requests);
        Assert.Equal("test-screening-model", request.Model);
        Assert.Equal(ScoringPrompts.QuickSystem, request.SystemPrompt);
        Assert.Equal(ScoringPrompts.QuickSchema, request.JsonSchema);
        AssertCarriesJobAndProfile(request.UserMessage);
    }

    [Fact]
    public async Task The_full_score_uses_the_writing_model_and_sends_the_job_and_profile()
    {
        var claude = new FakeClaudeJsonClient(FullReply);

        await FullAsync(claude);

        var request = Assert.Single(claude.Requests);
        Assert.Equal("test-writing-model", request.Model);
        Assert.Equal(ScoringPrompts.FullSystem, request.SystemPrompt);
        Assert.Equal(ScoringPrompts.FullSchema, request.JsonSchema);
        AssertCarriesJobAndProfile(request.UserMessage);
    }

    private static void AssertCarriesJobAndProfile(string message)
    {
        Assert.Contains("<description>\nBuild and run REST APIs in C# and .NET. Kubernetes a plus.\n</description>", message.ReplaceLineEndings("\n"));
        Assert.Contains("<title>Backend Developer</title>", message);
        Assert.Contains("<salary>RM 9,000 - 11,000 per month</salary>", message);
        Assert.Contains("\"PostgreSQL\"", message);
        Assert.Contains("\"level\": \"Expert\"", message);
        Assert.Contains("\"years\": 6", message);
        Assert.Contains("Senior Software Engineer", message);
        Assert.DoesNotContain("aisha@example.com", message);
        Assert.DoesNotContain("Aisha Rahman", message);
    }

    [Fact]
    public async Task Reads_a_full_reply_into_its_breakdown_matches_and_missing_skills()
    {
        var full = await FullAsync(new FakeClaudeJsonClient(FullReply));

        Assert.Equal(new ScoreBreakdown(Skills: 85, Seniority: 70, Domain: 60, LocationSalary: 90), full.Breakdown);
        Assert.Equal(["5 years of C# and .NET", "Built REST APIs", "Based in Kuala Lumpur"], full.TopMatches);
        Assert.Equal(["Kubernetes", "Go"], full.MissingSkills);
        Assert.Equal("test-writing-model", full.Model);
        // 0.40 * 85 + 0.25 * 70 + 0.15 * 60 + 0.20 * 90 = 34 + 17.5 + 9 + 18 = 78.5
        Assert.Equal(79, full.Total);
    }

    [Fact]
    public async Task Keeps_only_the_top_three_matches()
    {
        var claude = new FakeClaudeJsonClient("""
            { "skills": 80, "seniority": 80, "domain": 80, "locationSalary": 80, "topMatches": ["a", "b", "c", "d"], "missingSkills": [] }
            """);

        Assert.Equal(["a", "b", "c"], (await FullAsync(claude)).TopMatches);
    }

    [Fact]
    public async Task Asks_once_more_after_a_malformed_reply()
    {
        var claude = new FakeClaudeJsonClient("not json", FullReply);

        var full = await FullAsync(claude);

        Assert.Equal(2, claude.Requests.Count);
        Assert.Equal(85, full.Breakdown.Skills);
    }

    [Fact]
    public async Task Gives_up_after_two_malformed_replies()
    {
        var claude = new FakeClaudeJsonClient("not json", """{ "score": "high" }""");

        await Assert.ThrowsAsync<InvalidOperationException>(() => QuickAsync(claude));
        Assert.Equal(2, claude.Requests.Count);
    }

    [Fact]
    public async Task A_reply_missing_a_sub_score_is_malformed()
    {
        var missingDomain = """{ "skills": 80, "seniority": 80, "locationSalary": 80, "topMatches": [], "missingSkills": [] }""";
        var claude = new FakeClaudeJsonClient(missingDomain, missingDomain);

        await Assert.ThrowsAsync<InvalidOperationException>(() => FullAsync(claude));
    }

    [Theory]
    [InlineData(101)]
    [InlineData(-1)]
    public async Task Refuses_a_sub_score_outside_0_to_100(int skills)
    {
        var outOfRange = $$"""{ "skills": {{skills}}, "seniority": 80, "domain": 80, "locationSalary": 80, "topMatches": [], "missingSkills": [] }""";
        var claude = new FakeClaudeJsonClient(outOfRange, outOfRange);

        await Assert.ThrowsAsync<InvalidOperationException>(() => FullAsync(claude));
        Assert.Equal(2, claude.Requests.Count);
    }

    [Fact]
    public async Task Refuses_a_quick_score_outside_0_to_100()
    {
        var claude = new FakeClaudeJsonClient("""{ "score": 150 }""", """{ "score": 150 }""");

        await Assert.ThrowsAsync<InvalidOperationException>(() => QuickAsync(claude));
    }
}
