using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Scoring;

/// <summary>
/// Scores one screened job (design §4 step 3). Safe to run any number of times: it does nothing unless the job is still
/// Screened, and it reuses a stored quick score, so a retry after a failed full score pays only for the full score.
/// A job that ends Scored queues the Telegram flush, so its alert doesn't wait for the next minute.
/// </summary>
public sealed class ScoringJobs(
    LeaveNowDbContext db,
    IJobScorer scorer,
    IBackgroundJobClient backgroundJobs,
    TimeProvider clock,
    IOptions<PipelineOptions> options)
{
    public static void Enqueue(IBackgroundJobClient jobs, int jobId) =>
        jobs.Enqueue<ScoringJobs>(scoring => scoring.ScoreAsync(jobId, CancellationToken.None));

    [Queue("default")]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 60, 300, 900 })]
    public async Task ScoreAsync(int jobId, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        if (job is not { Status: JobStatus.Screened })
        {
            return;
        }

        var profile = (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var pipeline = options.Value;

        var quick = await db.JobScores.SingleOrDefaultAsync(s => s.JobPostingId == jobId && s.Stage == ScoreStage.Quick, cancellationToken);
        if (quick is null)
        {
            quick = JobScore.Quick(jobId, await scorer.QuickScoreAsync(job, profile, preferences, cancellationToken), clock.GetUtcNow());
            db.JobScores.Add(quick);
            await db.SaveChangesAsync(cancellationToken);
        }

        int? fullTotal = null;
        if (ScoringPolicy.NeedsFullScore(quick.Score, pipeline.ScreeningCutoff))
        {
            var full = JobScore.Full(jobId, await scorer.FullScoreAsync(job, profile, preferences, cancellationToken), clock.GetUtcNow());
            db.JobScores.Add(full);
            fullTotal = full.Score;
        }

        job.ApplyScoring(ScoringPolicy.Decide(quick.Score, fullTotal, pipeline.ScreeningCutoff, pipeline.ScoreThreshold));
        await db.SaveChangesAsync(cancellationToken);
        if (job.Status == JobStatus.Scored)
        {
            TelegramJobs.Enqueue(backgroundJobs);
        }
    }
}
