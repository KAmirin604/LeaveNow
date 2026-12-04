using Hangfire;
using LeaveNow.Core.Discovery;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Discovery;

/// <summary>
/// Hangfire entry points for discovery. The recurring tick fires every 15 minutes and scans only when
/// <see cref="ScanSchedule"/> says a scan is due, so the gap between scans is random (2-4 h) while the Hangfire
/// registration stays one fixed cron entry. Retries are off: the next scan is the retry.
/// </summary>
public sealed class DiscoveryJobs(
    LeaveNowDbContext db,
    DiscoveryRunner runner,
    IRandom random,
    TimeProvider clock,
    IOptions<DiscoveryOptions> options)
{
    public const string RecurringJobId = "discovery";
    public const string TickCron = "*/15 * * * *";

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.SingleAsync(cancellationToken);
        if (schedule.IsDue(clock.GetUtcNow()))
        {
            await ScanAsync(schedule, cancellationToken);
        }
    }

    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public async Task ScanNowAsync(CancellationToken cancellationToken) =>
        await ScanAsync(await db.ScanSchedules.SingleAsync(cancellationToken), cancellationToken);

    /// <summary>What Scan now and the Telegram /scan command do: one scan at once, due or not.</summary>
    public static void EnqueueScanNow(IBackgroundJobClient jobs) =>
        jobs.Enqueue<DiscoveryJobs>(discovery => discovery.ScanNowAsync(CancellationToken.None));

    /// <summary>Runs at every startup. AddOrUpdate is keyed by the ID, so restarts never add a second schedule.</summary>
    public static void Register(IRecurringJobManager recurringJobs, bool autoScan)
    {
        if (autoScan)
        {
            recurringJobs.AddOrUpdate<DiscoveryJobs>(RecurringJobId, jobs => jobs.TickAsync(CancellationToken.None), TickCron);
        }
        else
        {
            recurringJobs.RemoveIfExists(RecurringJobId);
        }
    }

    private async Task ScanAsync(ScanSchedule schedule, CancellationToken cancellationToken)
    {
        schedule.Started(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            await runner.RunAsync(cancellationToken);
        }
        finally
        {
            schedule.Finished(clock.GetUtcNow(), options.Value.Policy.NextScanDelay(random));
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
