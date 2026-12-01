using Hangfire;
using LeaveNow.Infrastructure.Discovery;
using LeaveNow.Infrastructure.Options;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveNow.Api.Endpoints;

public static class DiscoveryEndpoints
{
    public sealed record DiscoveryStatus(bool AutoScan, DateTimeOffset? NextScanAt, DateTimeOffset? LastStartedAt, DateTimeOffset? LastFinishedAt);

    public static RouteGroupBuilder MapDiscoveryEndpoints(this RouteGroupBuilder api)
    {
        var discovery = api.MapGroup("/discovery");
        discovery.MapGet("", Get);
        discovery.MapPost("/scan", ScanNow);
        return api;
    }

    private static async Task<IResult> Get(LeaveNowDbContext db, IOptions<DiscoveryOptions> options, CancellationToken cancellationToken)
    {
        var schedule = await db.ScanSchedules.AsNoTracking().SingleAsync(cancellationToken);
        return Results.Ok(new DiscoveryStatus(options.Value.AutoScan, schedule.NextScanAt, schedule.LastStartedAt, schedule.LastFinishedAt));
    }

    private static IResult ScanNow(IBackgroundJobClient jobs)
    {
        jobs.Enqueue<DiscoveryJobs>(discovery => discovery.ScanNowAsync(CancellationToken.None));
        return Results.Accepted();
    }
}
