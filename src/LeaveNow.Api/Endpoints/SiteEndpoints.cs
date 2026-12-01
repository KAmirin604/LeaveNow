using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class SiteEndpoints
{
    public sealed record SiteResponse(
        JobSource Site,
        string DisplayName,
        bool IsPaused,
        SitePauseReason? PauseReason,
        DateTimeOffset? PausedUntil,
        int ConsecutiveFailures,
        string? LastError,
        DateTimeOffset? LastScanAt,
        bool DryRunOnly);

    public static RouteGroupBuilder MapSiteEndpoints(this RouteGroupBuilder api)
    {
        var sites = api.MapGroup("/sites");
        sites.MapGet("", List);
        sites.MapPost("/{site}/resume", Resume);
        sites.MapPost("/{site}/login", OpenLogin);
        return api;
    }

    private static async Task<IResult> List(LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var states = await db.SiteStates.AsNoTracking().ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return Results.Ok(states.OrderBy(state => state.Site).Select(state => ToResponse(state, now)).ToList());
    }

    private static async Task<IResult> Resume(string site, LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!TryParseSite(site, out var source) || await db.SiteStates.FindAsync([source], cancellationToken) is not { } state)
        {
            return Results.NotFound();
        }

        state.Resume();
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(state, clock.GetUtcNow()));
    }

    private static IResult OpenLogin(string site, IBackgroundJobClient jobs)
    {
        if (!TryParseSite(site, out var source))
        {
            return Results.NotFound();
        }

        jobs.Enqueue<BrowserJobs>(browser => browser.OpenLoginAsync(source, CancellationToken.None));
        return Results.Accepted();
    }

    private static bool TryParseSite(string value, out JobSource source) =>
        Enum.TryParse(value, ignoreCase: true, out source) && Enum.IsDefined(source);

    private static SiteResponse ToResponse(SiteState state, DateTimeOffset now) => new(
        state.Site,
        JobSites.All[state.Site].DisplayName,
        state.IsPaused(now),
        state.PauseReason,
        state.PausedUntil,
        state.ConsecutiveFailures,
        state.LastError,
        state.LastScanAt,
        state.DryRunOnly);
}
