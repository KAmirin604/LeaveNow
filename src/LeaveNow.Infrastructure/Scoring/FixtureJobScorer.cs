using System.Text.Json;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;

namespace LeaveNow.Infrastructure.Scoring;

/// <param name="Full">Null when the quick score is meant to stop the job below the cutoff.</param>
public sealed record FixtureScore(int Quick, FixtureFullScore? Full);

public sealed record FixtureFullScore(ScoreBreakdown Breakdown, List<string> TopMatches, List<string> MissingSkills);

/// <summary>
/// An <see cref="IJobScorer"/> that never calls Claude: it answers with recorded scores by job title. A verification run
/// loads it from the file named by Claude:FixtureFile, the way <see cref="Sites.FixtureJobSite"/> replaces the real sites.
/// </summary>
public sealed class FixtureJobScorer(IReadOnlyDictionary<string, FixtureScore> scores) : IJobScorer
{
    public const string Model = "fixture";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<QuickScore> QuickScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken) =>
        Task.FromResult(new QuickScore(For(job).Quick, Model));

    public Task<FullScore> FullScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken)
    {
        var full = For(job).Full ?? throw new InvalidOperationException($"The fixture has no full score for '{job.Title}'.");
        return Task.FromResult(new FullScore(full.Breakdown, full.TopMatches, full.MissingSkills, Model));
    }

    private FixtureScore For(JobPosting job) =>
        scores.TryGetValue(job.Title, out var score) ? score : throw new InvalidOperationException($"The fixture has no score for '{job.Title}'.");

    public static FixtureJobScorer LoadFile(string path) =>
        new(JsonSerializer.Deserialize<Dictionary<string, FixtureScore>>(File.ReadAllText(path), Json) ?? []);
}
