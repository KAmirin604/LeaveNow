using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LeaveNow.Infrastructure.Notifications;

/// <summary>
/// Sends what the database says is unsent (decisions 1 to 3 of milestone 4): every Scored job as an alert, best score
/// first, then each unsent tailored PDF (milestone 5 decision 8), then each unsent notice. A sent alert moves its job to Notified, so the database is the outbox. A failed send
/// ends the pass and leaves the rest for the next one, so an outage loses nothing.
/// </summary>
public sealed class TelegramJobs(LeaveNowDbContext db, INotifier notifier, IDelay delay, TimeProvider clock, ILogger<TelegramJobs> logger)
{
    public const string RecurringJobId = "telegram-flush";

    /// <summary>Telegram allows about one message per second in one chat.</summary>
    public static readonly TimeSpan SendGap = TimeSpan.FromSeconds(1);

    private bool _anySent;

    public static void Enqueue(IBackgroundJobClient jobs) =>
        jobs.Enqueue<TelegramJobs>(telegram => telegram.FlushAsync(CancellationToken.None));

    /// <summary>Runs at every startup. AddOrUpdate is keyed by the ID, so restarts never add a second schedule.</summary>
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
            if (!await TrySendAsync(() => notifier.SendTailoredResumeAsync(message, pdf, cancellationToken), $"resume for job {job.Id}", cancellationToken))
            {
                return;
            }

            resume.SentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        var notices = await db.Notices.Where(notice => notice.SentAt == null).OrderBy(notice => notice.Id).ToListAsync(cancellationToken);
        foreach (var notice in notices)
        {
            if (!await TrySendAsync(() => notifier.SendNoticeAsync(notice.Text, cancellationToken), $"notice {notice.Id}", cancellationToken))
            {
                return;
            }

            notice.SentAt = clock.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }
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
