using System.Linq.Expressions;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class JobEndpoints
{
    public const int PageSize = 200;

    /// <param name="Score">The score that decided the status; null until the job is scored.</param>
    public sealed record JobListItem(
        int Id,
        JobSource Source,
        string Title,
        string Company,
        string? Location,
        string? SalaryText,
        DateTimeOffset? PostedAt,
        DateTimeOffset DiscoveredAt,
        JobStatus Status,
        string? RejectReason,
        string Url,
        int? Score);

    public sealed record FullScoreDetail(
        int Total,
        ScoreBreakdown Breakdown,
        IReadOnlyList<string> TopMatches,
        IReadOnlyList<string> MissingSkills,
        string Model,
        DateTimeOffset ScoredAt);

    /// <param name="FullScore">Null when the quick score stopped the job below the cutoff, or it isn't scored yet.</param>
    public sealed record JobDetail(JobListItem Job, int? QuickScore, FullScoreDetail? FullScore);

    private static readonly Expression<Func<JobPosting, JobListItem>> ToListItem = job => new JobListItem(
        job.Id, job.Source, job.Title, job.Company, job.Location, job.SalaryText, job.PostedAt,
        job.DiscoveredAt, job.Status, job.RejectReason, job.Url, job.Score);

    public static RouteGroupBuilder MapJobEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/jobs", List);
        api.MapGet("/jobs/{id:int}", Get);
        return api;
    }

    private static async Task<IResult> List(string? status, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var jobs = db.Jobs.AsNoTracking();
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<JobStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return Results.ValidationProblem(new ValidationErrors { { "status", $"Unknown status '{status}'." } });
            }

            jobs = jobs.Where(job => job.Status == parsed);
        }

        return Results.Ok(await jobs
            .OrderByDescending(job => job.DiscoveredAt)
            .ThenByDescending(job => job.Id)
            .Take(PageSize)
            .Select(ToListItem)
            .ToListAsync(cancellationToken));
    }

    private static async Task<IResult> Get(int id, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.AsNoTracking()
            .Where(job => job.Id == id)
            .Select(ToListItem)
            .SingleOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            return Results.NotFound();
        }

        var scores = await db.JobScores.AsNoTracking().Where(score => score.JobPostingId == id).ToListAsync(cancellationToken);
        var quick = scores.SingleOrDefault(score => score.Stage == ScoreStage.Quick);
        var full = scores.SingleOrDefault(score => score.Stage == ScoreStage.Full);
        return Results.Ok(new JobDetail(
            job,
            quick?.Score,
            full is { Breakdown: { } breakdown }
                ? new FullScoreDetail(full.Score, breakdown, full.TopMatches, full.MissingSkills, full.Model, full.CreatedAt)
                : null));
    }
}
