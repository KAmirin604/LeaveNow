using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Scoring;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class ScoringPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<int> AddScreenedJobAsync()
    {
        await using var db = _db.Create();
        var job = new JobPosting { ExternalId = "li-1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1" };
        job.MoveTo(JobStatus.Screened);
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    [Fact]
    public async Task A_full_score_round_trips_with_its_breakdown_matches_and_missing_skills()
    {
        var jobId = await AddScreenedJobAsync();
        await using (var db = _db.Create())
        {
            var full = new FullScore(new ScoreBreakdown(80, 70, 60, 90), ["C#", "REST APIs", "PostgreSQL"], ["Kubernetes"], "claude-sonnet-5-5");
            db.JobScores.Add(JobScore.Full(jobId, full, Now));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.JobScores.SingleAsync();

        Assert.Equal(jobId, saved.JobPostingId);
        Assert.Equal(ScoreStage.Full, saved.Stage);
        Assert.Equal(77, saved.Score);
        Assert.Equal(new ScoreBreakdown(80, 70, 60, 90), saved.Breakdown);
        Assert.Equal(["C#", "REST APIs", "PostgreSQL"], saved.TopMatches);
        Assert.Equal(["Kubernetes"], saved.MissingSkills);
        Assert.Equal("claude-sonnet-5-5", saved.Model);
        Assert.Equal(Now, saved.CreatedAt);
    }

    [Fact]
    public async Task A_quick_score_round_trips_without_a_breakdown()
    {
        var jobId = await AddScreenedJobAsync();
        await using (var db = _db.Create())
        {
            db.JobScores.Add(JobScore.Quick(jobId, new QuickScore(42, "claude-haiku-5-5"), Now));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.JobScores.SingleAsync();

        Assert.Equal(ScoreStage.Quick, saved.Stage);
        Assert.Equal(42, saved.Score);
        Assert.Null(saved.Breakdown);
        Assert.Empty(saved.TopMatches);
    }

    [Fact]
    public async Task A_job_holds_at_most_one_score_per_stage()
    {
        var jobId = await AddScreenedJobAsync();
        await using (var db = _db.Create())
        {
            db.JobScores.Add(JobScore.Quick(jobId, new QuickScore(42, "claude-haiku-5-5"), Now));
            await db.SaveChangesAsync();
        }

        await using var again = _db.Create();
        again.JobScores.Add(JobScore.Quick(jobId, new QuickScore(43, "claude-haiku-5-5"), Now));

        await Assert.ThrowsAsync<DbUpdateException>(() => again.SaveChangesAsync());
    }

    [Fact]
    public async Task The_deciding_score_round_trips_on_the_job()
    {
        var jobId = await AddScreenedJobAsync();
        await using (var db = _db.Create())
        {
            (await db.Jobs.SingleAsync(j => j.Id == jobId)).ApplyScoring(new ScoringDecision(JobStatus.Scored, 77));
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var saved = await fresh.Jobs.SingleAsync();

        Assert.Equal(JobStatus.Scored, saved.Status);
        Assert.Equal(77, saved.Score);
    }
}
