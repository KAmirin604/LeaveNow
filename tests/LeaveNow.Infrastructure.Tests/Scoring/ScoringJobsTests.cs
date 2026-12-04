using System.Reflection;
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Scoring;
using LeaveNow.Tests;
using Microsoft.EntityFrameworkCore;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace LeaveNow.Infrastructure.Tests.Scoring;

public sealed class ScoringJobsTests : IDisposable
{
    private const string Haiku = "test-screening-model";
    private const string Sonnet = "test-writing-model";

    // 0.40 * 80 + 0.25 * 75 + 0.15 * 70 + 0.20 * 70 = 32 + 18.75 + 10.5 + 14 = 75.25
    private const string FullReplyTotalling75 = """
        { "skills": 80, "seniority": 75, "domain": 70, "locationSalary": 70, "topMatches": ["C#"], "missingSkills": ["Go"] }
        """;

    private readonly TestDb _db = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
    private readonly RecordingJobClient _jobs = new();

    public void Dispose() => _db.Dispose();

    private async Task<int> AddJobAsync(JobStatus status = JobStatus.Screened)
    {
        await using var db = _db.Create();
        var job = new JobPosting { ExternalId = "li-1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1", Description = "Build APIs in C#." };
        if (status == JobStatus.Rejected)
        {
            job.Reject("Excluded company: Acme");
        }
        else
        {
            job.MoveTo(JobStatus.Screened);
        }

        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    private async Task ScoreAsync(int jobId, FakeClaudeJsonClient claude)
    {
        await using var db = _db.Create();
        var scorer = new ClaudeJobScorer(claude, MsOptions.Create(new ClaudeOptions { ScreeningModel = Haiku, WritingModel = Sonnet }));
        await new ScoringJobs(db, scorer, _jobs, _clock, MsOptions.Create(new PipelineOptions())).ScoreAsync(jobId, CancellationToken.None);
    }

    private async Task<(JobPosting Job, List<JobScore> Scores)> LoadAsync(int jobId)
    {
        await using var db = _db.Create();
        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId);
        var scores = await db.JobScores.AsNoTracking().Where(s => s.JobPostingId == jobId).OrderBy(s => s.Id).ToListAsync();
        return (job, scores);
    }

    [Fact]
    public async Task A_quick_score_below_the_cutoff_ends_below_threshold_without_a_full_score()
    {
        var jobId = await AddJobAsync();
        var claude = new FakeClaudeJsonClient("""{ "score": 40 }""");

        await ScoreAsync(jobId, claude);

        var (job, scores) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.BelowThreshold, job.Status);
        Assert.Equal(40, job.Score);
        var quick = Assert.Single(scores);
        Assert.Equal(ScoreStage.Quick, quick.Stage);
        Assert.Equal(40, quick.Score);
        Assert.Equal(Haiku, quick.Model);
        Assert.Equal([Haiku], claude.Requests.Select(r => r.Model));
        Assert.Empty(_jobs.Created);
    }

    [Fact]
    public async Task A_good_quick_score_gets_a_full_score_that_decides_the_status()
    {
        var jobId = await AddJobAsync();
        var claude = new FakeClaudeJsonClient("""{ "score": 80 }""", FullReplyTotalling75);

        await ScoreAsync(jobId, claude);

        var (job, scores) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Scored, job.Status);
        Assert.Equal(75, job.Score);
        Assert.Equal([(ScoreStage.Quick, 80), (ScoreStage.Full, 75)], scores.Select(s => (s.Stage, s.Score)));
        Assert.Equal(new ScoreBreakdown(80, 75, 70, 70), scores[1].Breakdown);
        Assert.Equal(["C#"], scores[1].TopMatches);
        Assert.Equal(["Go"], scores[1].MissingSkills);
        Assert.Equal(Sonnet, scores[1].Model);
        Assert.Equal(_clock.Now, scores[1].CreatedAt);
        Assert.Equal([Haiku, Sonnet], claude.Requests.Select(r => r.Model));
        var flush = Assert.Single(_jobs.Created);
        Assert.Equal(typeof(TelegramJobs), flush.Type);
        Assert.Equal(nameof(TelegramJobs.FlushAsync), flush.Method.Name);
    }

    [Fact]
    public async Task Running_twice_makes_no_second_claude_call_and_no_extra_rows()
    {
        var jobId = await AddJobAsync();
        var claude = new FakeClaudeJsonClient("""{ "score": 80 }""", FullReplyTotalling75);
        await ScoreAsync(jobId, claude);

        await ScoreAsync(jobId, claude);

        Assert.Equal(2, claude.Requests.Count);
        Assert.Equal(2, (await LoadAsync(jobId)).Scores.Count);
    }

    [Fact]
    public async Task A_retry_after_a_failed_full_score_reuses_the_stored_quick_score()
    {
        var jobId = await AddJobAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ScoreAsync(jobId, new FakeClaudeJsonClient("""{ "score": 80 }""", "not json", "still not json")));
        var (failed, kept) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Screened, failed.Status);
        Assert.Equal(ScoreStage.Quick, Assert.Single(kept).Stage);

        var retry = new FakeClaudeJsonClient(FullReplyTotalling75);
        await ScoreAsync(jobId, retry);

        Assert.Equal([Sonnet], retry.Requests.Select(r => r.Model));
        var (job, scores) = await LoadAsync(jobId);
        Assert.Equal(JobStatus.Scored, job.Status);
        Assert.Equal(2, scores.Count);
    }

    [Fact]
    public async Task A_job_that_is_not_screened_is_left_alone()
    {
        var jobId = await AddJobAsync(JobStatus.Rejected);
        var claude = new FakeClaudeJsonClient();

        await ScoreAsync(jobId, claude);

        Assert.Empty(claude.Requests);
        Assert.Empty((await LoadAsync(jobId)).Scores);
    }

    [Fact]
    public void Runs_on_the_general_queue_and_retries_after_1_5_and_15_minutes()
    {
        var method = typeof(ScoringJobs).GetMethod(nameof(ScoringJobs.ScoreAsync))!;

        Assert.Equal("default", method.GetCustomAttribute<QueueAttribute>()!.Queue);
        var retry = method.GetCustomAttribute<AutomaticRetryAttribute>()!;
        Assert.Equal(3, retry.Attempts);
        Assert.Equal([60, 300, 900], retry.DelaysInSeconds);
    }
}
