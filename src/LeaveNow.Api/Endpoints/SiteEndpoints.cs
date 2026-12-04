using Hangfire;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Browser;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class SiteEndpoints
{
    public const int DryRunShots = 3;

    /// <param name="LatestDryRuns">The latest dry runs with a screenshot, newest first, to check before turning dry run off.</param>
    public sealed record SiteResponse(
        JobSource Site,
        string DisplayName,
        bool IsPaused,
        SitePauseReason? PauseReason,
        DateTimeOffset? PausedUntil,
        int ConsecutiveFailures,
        string? LastError,
        DateTimeOffset? LastScanAt,
        bool DryRunOnly,
        IReadOnlyList<DryRunShot> LatestDryRuns);

    public sealed record DryRunShot(int AttemptId, int JobId, string JobTitle, string Company, DateTimeOffset? FinishedAt, string ScreenshotUrl);

    public sealed record DryRunRequest(bool DryRunOnly);

    public static RouteGroupBuilder MapSiteEndpoints(this RouteGroupBuilder api)
    {
        var sites = api.MapGroup("/sites");
        sites.MapGet("", List);
        sites.MapPost("/{site}/resume", Resume);
        sites.MapPost("/{site}/login", OpenLogin);
        sites.MapPut("/{site}/dry-run", SetDryRun);
        return api;
    }

    private static async Task<IResult> List(LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var states = await db.SiteStates.AsNoTracking().ToListAsync(cancellationToken);
        var shots = await DryRunShotsAsync(db, cancellationToken);
        var now = clock.GetUtcNow();
        return Results.Ok(states.OrderBy(state => state.Site).Select(state => ToResponse(state, now, shots)).ToList());
    }

    private static async Task<IResult> Resume(string site, LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!TryParseSite(site, out var source) || await db.SiteStates.FindAsync([source], cancellationToken) is not { } state)
        {
            return Results.NotFound();
        }

        state.Resume();
        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(ToResponse(state, clock.GetUtcNow(), await DryRunShotsAsync(db, cancellationToken)));
    }

    /// <summary>Design §8: dry run starts on for each site; the user turns it off after checking the dry-run screenshots.</summary>
    private static async Task<IResult> SetDryRun(
        string site, DryRunRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (!TryParseSite(site, out var source) || await db.SiteStates.FindAsync([source], cancellationToken) is not { } state)
        {
            return Results.NotFound();
        }

        state.DryRunOnly = request.DryRunOnly;
        await db.SaveChangesAsync(cancellationToken);
        if (!request.DryRunOnly)
        {
            ApplyJobs.Enqueue(jobs);
        }

        return Results.Ok(ToResponse(state, clock.GetUtcNow(), await DryRunShotsAsync(db, cancellationToken)));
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

    private static async Task<ILookup<JobSource, DryRunShot>> DryRunShotsAsync(LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.ApplicationAttempts.AsNoTracking()
            .Where(a => a.Outcome == ApplyOutcome.DryRun && a.ScreenshotPath != null)
            .Join(db.Jobs, a => a.JobPostingId, j => j.Id, (a, j) => new { Attempt = a, j.Source, j.Title, j.Company })
            .OrderByDescending(row => row.Attempt.Id)
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => row.Source)
            .SelectMany(group => group.Take(DryRunShots))
            .ToLookup(
                row => row.Source,
                row => new DryRunShot(row.Attempt.Id, row.Attempt.JobPostingId, row.Title, row.Company, row.Attempt.FinishedAt, ApplyingEndpoints.ScreenshotUrl(row.Attempt)!));
    }

    private static SiteResponse ToResponse(SiteState state, DateTimeOffset now, ILookup<JobSource, DryRunShot> shots) => new(
        state.Site,
        JobSites.All[state.Site].DisplayName,
        state.IsPaused(now),
        state.PauseReason,
        state.PausedUntil,
        state.ConsecutiveFailures,
        state.LastError,
        state.LastScanAt,
        state.DryRunOnly,
        [.. shots[state.Site]]);
}
