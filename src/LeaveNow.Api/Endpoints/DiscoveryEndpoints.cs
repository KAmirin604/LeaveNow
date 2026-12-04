using Hangfire;
using LeaveNow.Core.Discovery;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Api.Endpoints;

public static class DiscoveryEndpoints
{
    /// <param name="Paused">Automatic scans are paused (Telegram /pause, or the dashboard). A manual scan still runs.</param>
    public sealed record DiscoveryStatus(bool AutoScan, bool Paused, DateTimeOffset? NextScanAt, DateTimeOffset? LastStartedAt, DateTimeOffset? LastFinishedAt);

    public static RouteGroupBuilder MapDiscoveryEndpoints(this RouteGroupBuilder api)
    {
        var discovery = api.MapGroup("/discovery");
        discovery.MapGet("", Get);
        discovery.MapPost("/scan", ScanNow);
        discovery.MapPost("/pause", (LeaveNowDbContext db, IOptions<DiscoveryOptions> options, CancellationToken cancellationToken) =>
            SetPausedAsync(db, options, schedule => schedule.Pause(), cancellationToken));
        discovery.MapPost("/resume", (LeaveNowDbContext db, IOptions<DiscoveryOptions> options, CancellationToken cancellationToken) =>
            SetPausedAsync(db, options, schedule => schedule.Resume(), cancellationToken));
        return api;
    }

    private static async Task<IResult> Get(LeaveNowDbContext db, IOptions<DiscoveryOptions> options, CancellationToken cancellationToken) =>
        Results.Ok(ToStatus(await db.ScanSchedules.AsNoTracking().SingleAsync(cancellationToken), options.Value));

    private static IResult ScanNow(IBackgroundJobClient jobs)
    {
        DiscoveryJobs.EnqueueScanNow(jobs);
        return Results.Accepted();
    }

    private static async Task<IResult> SetPausedAsync(
        LeaveNowDbContext db, IOptions<DiscoveryOptions> options, Action<ScanSchedule> change, CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.SingleAsync(cancellationToken);
        change(schedule);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToStatus(schedule, options.Value));
    }

    private static DiscoveryStatus ToStatus(ScanSchedule schedule, DiscoveryOptions options) =>
        new(options.AutoScan, schedule.Paused, schedule.NextScanAt, schedule.LastStartedAt, schedule.LastFinishedAt);
}
