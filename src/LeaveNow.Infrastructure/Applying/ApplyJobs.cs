using Hangfire;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Discovery;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Notifications;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LeaveNow.Infrastructure.Applying;

/// <summary>
/// The apply tick (design Â§4 step 6, milestone 6 decisions 2 to 6). Every minute, on the browser worker, it restarts
/// any form a crash interrupted, hands external jobs to the user, and lets <see cref="ApplyScheduler"/> pick at most one
/// job whose form to open. Each attempt is saved before the form opens and again when it ends, and its result reaches
/// Telegram through the flush.
/// </summary>
public sealed class ApplyJobs(
    LeaveNowDbContext db,
    IEnumerable<IJobSite> sites,
    IBrowserSession browser,
    INotifier notifier,
    IBackgroundJobClient backgroundJobs,
    IRandom random,
    TimeProvider clock,
    IOptions<PipelineOptions> pipeline,
    IOptions<DiscoveryOptions> discovery,
    IOptions<StorageOptions> storage,
    ILogger<ApplyJobs> logger)
{
    public const string RecurringJobId = "apply";

    private ApplyRules Rules => new(pipeline.Value.ApplyCancelWindow, pipeline.Value.DailyApplyCap, pipeline.Value.ApplyMinGap, pipeline.Value.ApplyMaxGap);

    /// <summary>Runs at every startup. AddOrUpdate is keyed by the ID, so restarts never add a second schedule.</summary>
    public static void Register(IRecurringJobManager recurringJobs) =>
        recurringJobs.AddOrUpdate<ApplyJobs>(RecurringJobId, apply => apply.TickAsync(CancellationToken.None), Cron.Minutely());

    /// <summary>A tick now rather than at the next minute, after something that may let a job go ahead.</summary>
    public static void Enqueue(IBackgroundJobClient jobs) =>
        jobs.Enqueue<ApplyJobs>(apply => apply.TickAsync(CancellationToken.None));

    public static string ScreenshotPath(StorageOptions storage, int jobId, int attemptId) =>
        Path.GetFullPath(Path.Combine(storage.DataDirectory, "screenshots", $"{jobId}-{attemptId}.png"));

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var changed = await CancelInterruptedAsync(now, cancellationToken);

        var plan = ApplyScheduler.Plan(
            await CandidatesAsync(cancellationToken),
            await SitesAsync(now, cancellationToken),
            await HistoryAsync(now, cancellationToken),
            Rules,
            now);

        foreach (var jobId in plan.SendToUser)
        {
            var job = await db.Jobs.SingleAsync(j => j.Id == jobId, cancellationToken);
            job.MoveTo(JobStatus.NeedsManual);
            var attempt = ApplicationAttempt.Start(jobId, dryRun: false, now);
            attempt.Finish(ApplyOutcome.NeedsManual, now);
            db.ApplicationAttempts.Add(attempt);
            await db.SaveChangesAsync(cancellationToken);
            changed = true;
        }

        if (plan.CapReached)
        {
            changed |= await AddCapNoticeAsync(now, cancellationToken);
        }

        if (plan.Apply is { } applyTo)
        {
            await ApplyAsync(applyTo, cancellationToken);
            changed = true;
        }

        if (changed)
        {
            TelegramJobs.Enqueue(backgroundJobs);
        }
    }

    /// <summary>
    /// Only this tick drives forms, one at a time, so an unfinished attempt was cut off (design Â§7): it starts again
    /// from the beginning, unless Submit may have been pressed. That one is unconfirmed and goes to the user, never
    /// retried (milestone 6b decision 4). Returns whether there is a result for Telegram.
    /// </summary>
    private async Task<bool> CancelInterruptedAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var interrupted = await db.ApplicationAttempts.Where(a => a.FinishedAt == null).ToListAsync(cancellationToken);
        var submitted = new HashSet<int>();
        foreach (var attempt in interrupted)
        {
            var next = now + ApplyScheduler.NextGap(Rules, random);
            if (attempt.SubmitPressedAt is null)
            {
                attempt.Finish(ApplyOutcome.Cancelled, now, "Interrupted before it finished. The form starts again from the beginning.", next);
            }
            else
            {
                attempt.Finish(ApplyOutcome.Unconfirmed, now, "Interrupted after Submit was pressed, before the result was seen.", next);
                submitted.Add(attempt.JobPostingId);
            }
        }

        var applying = await db.Jobs.Where(j => j.Status == JobStatus.Applying).ToListAsync(cancellationToken);
        foreach (var job in applying)
        {
            job.MoveTo(submitted.Contains(job.Id) ? JobStatus.NeedsManual : JobStatus.Tailored);
        }

        await db.SaveChangesAsync(cancellationToken);
        return submitted.Count > 0;
    }

    private async Task<List<ApplyCandidate>> CandidatesAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Jobs
            .Where(j => j.Status == JobStatus.Tailored)
            .Join(db.TailoredResumes, j => j.Id, r => r.JobPostingId, (j, r) => new
            {
                j.Id,
                j.Source,
                j.ApplyType,
                r.CreatedAt,
                r.SentAt,
                HasOpenQuestion = db.PendingQuestions.Any(q => q.JobPostingId == j.Id && q.Answer == null),
                HasDryRun = db.ApplicationAttempts.Any(a => a.JobPostingId == j.Id && a.Outcome == ApplyOutcome.DryRun),
            })
            .ToListAsync(cancellationToken);

        // Without Telegram there is no Cancel button to wait for, so the window starts when the resume is made.
        var telegram = notifier.IsConfigured;
        return rows
            .Select(r => new ApplyCandidate(r.Id, r.Source, r.ApplyType, r.CreatedAt, telegram ? r.SentAt : r.CreatedAt, r.HasOpenQuestion, r.HasDryRun))
            .ToList();
    }

    private async Task<Dictionary<JobSource, SiteApplyState>> SitesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var states = await db.SiteStates.AsNoTracking().ToListAsync(cancellationToken);
        return states.ToDictionary(
            s => s.Site,
            s => new SiteApplyState(sites.Any(site => site.Source == s.Site && site.CanApply), s.IsPaused(now), s.DryRunOnly));
    }

    private async Task<ApplyHistory> HistoryAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-2);
        var recent = await db.ApplicationAttempts.AsNoTracking().Where(a => a.StartedAt >= since).ToListAsync(cancellationToken);
        var nextApplyAt = await db.ApplicationAttempts.MaxAsync(a => a.NextApplyAt, cancellationToken);
        return new ApplyHistory(ApplyScheduler.CountToday(recent, now, clock.LocalTimeZone), nextApplyAt);
    }

    private async Task<bool> AddCapNoticeAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, clock.LocalTimeZone).DateTime);
        var key = Notice.ApplyCapKey(day);
        if (await db.Notices.AnyAsync(n => n.DedupeKey == key, cancellationToken))
        {
            return false;
        }

        db.Notices.Add(Notice.ApplyCapReached(pipeline.Value.DailyApplyCap, now, day));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }

    private async Task ApplyAsync(int jobId, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId, cancellationToken);
        var site = sites.Single(s => s.Source == job.Source);
        var state = await db.SiteStates.SingleAsync(s => s.Site == job.Source, cancellationToken);
        var resume = await db.TailoredResumes.AsNoTracking().SingleAsync(r => r.JobPostingId == jobId, cancellationToken);
        var profile = (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();
        var preferences = await db.Preferences.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new JobPreferences();
        var bank = await db.AnswerBank.AsNoTracking().ToListAsync(cancellationToken);

        var attempt = ApplicationAttempt.Start(jobId, state.DryRunOnly, clock.GetUtcNow());
        db.ApplicationAttempts.Add(attempt);
        job.MoveTo(JobStatus.Applying);
        await db.SaveChangesAsync(cancellationToken);

        var answers = new AnswerResolver(new ApplicantFacts(profile, preferences, bank, resume.PdfPath, job.Location));
        try
        {
            var result = await site.ApplyAsync(
                job,
                ResumeFile.For(resume.PdfPath, profile.Contact.FullName),
                answers,
                attempt.DryRun,
                async token =>
                {
                    attempt.SubmitPressedAt = clock.GetUtcNow();
                    await db.SaveChangesAsync(token);
                },
                cancellationToken);
            state.RecordSuccess();
            await RecordAsync(job, attempt, result, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && attempt.SubmitPressedAt is not null)
        {
            // The form may already be with the employer, so a retry could apply twice: the user checks instead.
            var failedAt = clock.GetUtcNow();
            job.MoveTo(JobStatus.NeedsManual);
            attempt.Finish(ApplyOutcome.Unconfirmed, failedAt, $"Error after Submit was pressed: {exception.Message}", failedAt + ApplyScheduler.NextGap(Rules, random));
            logger.LogWarning(exception, "Applying to job {JobId} failed after Submit was pressed", job.Id);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RecordFailureAsync(job, attempt, state, site, exception, cancellationToken);
        }

        var now = clock.GetUtcNow();
        await db.AnswerBank
            .Where(a => answers.UsedBankEntries.Contains(a.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.LastUsedAt, now), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Applying to job {JobId} ended {Outcome} (dry run: {DryRun})", jobId, attempt.Outcome, attempt.DryRun);
    }

    private async Task RecordAsync(JobPosting job, ApplicationAttempt attempt, ApplyResult result, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var next = now + ApplyScheduler.NextGap(Rules, random);
        switch (result)
        {
            case ApplyResult.Submitted submitted:
                await SaveScreenshotAsync(attempt, submitted.Screenshot, cancellationToken);
                job.MoveTo(JobStatus.Applied);
                attempt.Finish(ApplyOutcome.Applied, now, nextApplyAt: next);
                break;
            case ApplyResult.StoppedBeforeSubmit stopped:
                await SaveScreenshotAsync(attempt, stopped.Screenshot, cancellationToken);
                job.MoveTo(JobStatus.Tailored);
                attempt.Finish(ApplyOutcome.DryRun, now, nextApplyAt: next);
                break;
            case ApplyResult.Unconfirmed unconfirmed:
                if (unconfirmed.Screenshot is { } shot)
                {
                    await SaveScreenshotAsync(attempt, shot, cancellationToken);
                }

                job.MoveTo(JobStatus.NeedsManual);
                attempt.Finish(ApplyOutcome.Unconfirmed, now, unconfirmed.Reason, next);
                break;
            case ApplyResult.NeedsAnswers needs:
                foreach (var field in needs.Fields)
                {
                    db.PendingQuestions.Add(PendingQuestion.Ask(job.Id, field, now));
                }

                job.MoveTo(JobStatus.Tailored);
                attempt.Finish(ApplyOutcome.NeedsAnswer, now, $"Needs an answer: {string.Join("; ", needs.Fields.Select(f => f.Label))}", next);
                break;
            case ApplyResult.OffSite:
                job.MoveTo(JobStatus.NeedsManual);
                attempt.Finish(ApplyOutcome.NeedsManual, now, nextApplyAt: next);
                break;
        }
    }

    /// <summary>Like a failed page during discovery (design Â§7): the site's failure count rises and may pause it.</summary>
    private async Task RecordFailureAsync(
        JobPosting job, ApplicationAttempt attempt, SiteState state, IJobSite site, Exception exception, CancellationToken cancellationToken)
    {
        if (await browser.ScreenshotAsync(cancellationToken) is { } screenshot)
        {
            await SaveScreenshotAsync(attempt, screenshot, cancellationToken);
        }

        var capture = await browser.SaveDebugCaptureAsync($"{site.Source}-apply", cancellationToken);
        var now = clock.GetUtcNow();
        var problem = exception is SiteProblemException siteProblem ? siteProblem.Problem : SiteProblem.PageFailed;
        var wasPaused = state.IsPaused(now);
        state.RecordProblem(problem, exception.Message, now, discovery.Value.Policy);
        if (!wasPaused && state.IsPaused(now))
        {
            db.Notices.Add(Notice.SitePaused(state, now));
        }

        job.Fail(exception.Message);
        attempt.Finish(ApplyOutcome.Failed, now, exception.Message, now + ApplyScheduler.NextGap(Rules, random));
        logger.LogWarning(exception, "Applying to job {JobId} failed ({Problem}); debug capture: {Capture}", job.Id, problem, capture ?? "none");
    }

    private async Task SaveScreenshotAsync(ApplicationAttempt attempt, byte[] screenshot, CancellationToken cancellationToken)
    {
        var path = ScreenshotPath(storage.Value, attempt.JobPostingId, attempt.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, screenshot, cancellationToken);
        attempt.ScreenshotPath = path;
    }
}
