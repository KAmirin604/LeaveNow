using Hangfire;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LeaveNow.Infrastructure.Notifications;

public sealed class TelegramJobs(LeaveNowDbContext db, INotifier notifier, IDelay delay, TimeProvider clock, ILogger<TelegramJobs> logger)
{
    public const string RecurringJobId = "telegram-flush";

    /// <summary>Telegram allows about one message per second in one chat.</summary>
    public static readonly TimeSpan SendGap = TimeSpan.FromSeconds(1);

    /// <summary>An unanswered question is sent again, at the bottom of the chat, once it has waited this long.</summary>
    public static readonly TimeSpan QuestionReminderAfter = TimeSpan.FromHours(3);

    private bool _anySent;

    /// <summary>Unanswered questions whose job is still waiting on them, in the order they were asked.</summary>
    public static IQueryable<PendingQuestion> WaitingQuestions(LeaveNowDbContext db) => db.PendingQuestions
        .Where(q => q.Answer == null && db.Jobs.Any(j => j.Id == q.JobPostingId && j.Status == JobStatus.Tailored))
        .OrderBy(q => q.Id);

    public static string ResendText(int count) =>
        $"Still waiting on {count} {(count == 1 ? "question" : "questions")}. Re-sent below: reply to each one.";

    public static void Enqueue(IBackgroundJobClient jobs) =>
        jobs.Enqueue<TelegramJobs>(telegram => telegram.FlushAsync(CancellationToken.None));

    public static void Register(IRecurringJobManager recurringJobs) =>
        recurringJobs.AddOrUpdate<TelegramJobs>(RecurringJobId, telegram => telegram.FlushAsync(CancellationToken.None), Cron.Minutely());

    [Queue("default")]
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    [AutomaticRetry(Attempts = 0)]
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (!notifier.IsConfigured)
        {
            return;
        }

        var jobs = await db.Jobs
            .Where(job => job.Status == JobStatus.Scored)
            .OrderByDescending(job => job.Score)
            .ThenBy(job => job.Id)
            .ToListAsync(cancellationToken);
        var alerts = await JobAlerts.LoadAsync(db, jobs, cancellationToken);
        foreach (var job in jobs)
        {
            if (!await TrySendAsync(() => notifier.SendJobAlertAsync(alerts[job.Id], cancellationToken), $"job {job.Id}", cancellationToken))
            {
                return;
            }

            job.MoveTo(JobStatus.Notified);
            await db.SaveChangesAsync(cancellationToken);
        }

        var unsent = await db.TailoredResumes
            .Where(r => r.SentAt == null)
            .Join(db.Jobs.Where(j => j.Status == JobStatus.Tailored || j.Status == JobStatus.Failed), r => r.JobPostingId, j => j.Id, (r, j) => new { Resume = r, Job = j })
            .OrderBy(pair => pair.Resume.Id)
            .ToListAsync(cancellationToken);
        foreach (var (resume, job) in unsent.Select(pair => (pair.Resume, pair.Job)))
        {
            var message = await TailoredResumeMessages.LoadAsync(db, job, resume, cancellationToken);
            var pdf = await File.ReadAllBytesAsync(resume.PdfPath, cancellationToken);
            var messageId = 0;
            if (!await TrySendAsync(async () => messageId = await notifier.SendTailoredResumeAsync(message, pdf, cancellationToken), $"resume for job {job.Id}", cancellationToken))
            {
                return;
            }

            resume.TelegramMessageId = messageId;

            // LeaveNow types the letter into forms it fills itself, so only a job you apply to yourself needs the PDF; /coverletter sends any other.
            if (message.AppliesOnCompanySite && resume.CoverLetterPdfPath is { } coverLetterPath)
            {
                var coverLetter = await File.ReadAllBytesAsync(coverLetterPath, cancellationToken);
                if (!await TrySendAsync(() => notifier.SendCoverLetterAsync(message, coverLetter, cancellationToken), $"cover letter for job {job.Id}", cancellationToken))
                {
                    return;
                }
            }

            resume.SentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        if (!await RemindAsync(cancellationToken))
        {
            return;
        }

        var questions = await db.PendingQuestions
            .Where(q => q.TelegramMessageId == null && q.Answer == null)
            .Join(db.Jobs, q => q.JobPostingId, j => j.Id, (q, j) => new { Question = q, Job = j })
            .Where(pair => pair.Job.Status == JobStatus.Tailored)
            .OrderBy(pair => pair.Question.Id)
            .ToListAsync(cancellationToken);
        foreach (var (question, job) in questions.Select(pair => (pair.Question, pair.Job)))
        {
            var messageId = 0;
            if (!await TrySendAsync(async () => messageId = await notifier.SendQuestionAsync(ApplyMessages.Question(question, job), cancellationToken), $"question {question.Id}", cancellationToken))
            {
                return;
            }

            question.TelegramMessageId = messageId;
            question.SentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        var results = await db.ApplicationAttempts
            .Where(a => a.NotifiedAt == null && ApplicationAttempt.ReportedOutcomes.Contains(a.Outcome))
            .Join(db.Jobs, a => a.JobPostingId, j => j.Id, (a, j) => new { Attempt = a, Job = j })
            .OrderBy(pair => pair.Attempt.Id)
            .ToListAsync(cancellationToken);
        foreach (var (attempt, job) in results.Select(pair => (pair.Attempt, pair.Job)))
        {
            if (!await TrySendAsync(() => SendResultAsync(attempt, job, cancellationToken), $"apply result {attempt.Id}", cancellationToken))
            {
                return;
            }

            attempt.NotifiedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            await MarkResumeFinishedAsync(attempt, job, cancellationToken);
        }

        var notices = await db.Notices.Where(notice => notice.SentAt == null).OrderBy(notice => notice.Id).ToListAsync(cancellationToken);
        foreach (var notice in notices)
        {
            if (!await TrySendAsync(() => notifier.SendNoticeAsync(notice.Text, notice.Button, cancellationToken), $"notice {notice.Id}", cancellationToken))
            {
                return;
            }

            notice.SentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task SendResultAsync(ApplicationAttempt attempt, JobPosting job, CancellationToken cancellationToken)
    {
        var message = ApplyMessages.Result(attempt, job);
        if (attempt.Outcome == ApplyOutcome.NeedsManual)
        {
            var pdfPath = await db.TailoredResumes.Where(r => r.JobPostingId == job.Id).Select(r => r.PdfPath).SingleAsync(cancellationToken);
            await notifier.SendApplyYourselfAsync(message, await File.ReadAllBytesAsync(pdfPath, cancellationToken), cancellationToken);
            return;
        }

        var screenshot = attempt.ScreenshotPath is { } path && File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
        await notifier.SendApplyResultAsync(message, screenshot, cancellationToken);
    }

    private static string? FinishedLabel(ApplyOutcome? outcome) => outcome switch
    {
        ApplyOutcome.Applied => "Applied",
        ApplyOutcome.NeedsManual => "Apply yourself: see the message below",
        ApplyOutcome.Failed => "Application failed: see the message below",
        ApplyOutcome.Unconfirmed => "Submit pressed but not confirmed: see the message below",
        _ => null,
    };

    private async Task MarkResumeFinishedAsync(ApplicationAttempt attempt, JobPosting job, CancellationToken cancellationToken)
    {
        if (FinishedLabel(attempt.Outcome) is not { } label)
        {
            return;
        }

        var resume = await db.TailoredResumes.SingleOrDefaultAsync(r => r.JobPostingId == job.Id, cancellationToken);
        if (resume?.TelegramMessageId is not { } messageId)
        {
            return;
        }

        try
        {
            await delay.WaitAsync(SendGap, cancellationToken);
            var message = await TailoredResumeMessages.LoadAsync(db, job, resume, cancellationToken);
            await notifier.MarkResumeFinishedAsync(messageId, message, label, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Couldn't mark the resume message for job {JobId} as finished", job.Id);
        }
    }

    private async Task<bool> RemindAsync(CancellationToken cancellationToken)
    {
        var due = clock.GetUtcNow() - QuestionReminderAfter;
        var stale = await WaitingQuestions(db)
            .Where(q => q.TelegramMessageId != null && (q.SentAt ?? q.AskedAt) <= due)
            .ToListAsync(cancellationToken);
        if (stale.Count == 0)
        {
            return true;
        }

        if (!await TrySendAsync(() => notifier.SendNoticeAsync(ResendText(stale.Count), null, cancellationToken), "question reminder", cancellationToken))
        {
            return false;
        }

        stale.ForEach(question => question.Resend());
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<bool> TrySendAsync(Func<Task> send, string what, CancellationToken cancellationToken)
    {
        if (_anySent)
        {
            await delay.WaitAsync(SendGap, cancellationToken);
        }

        _anySent = true;
        try
        {
            await send();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Telegram send failed for {What}; the next pass retries it", what);
            return false;
        }
    }
}
