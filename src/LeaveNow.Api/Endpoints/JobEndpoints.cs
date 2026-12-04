using System.Linq.Expressions;
using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class JobEndpoints
{
    public const int PageSize = 200;

    /// <param name="Score">The score that decided the status; null until the job is scored.</param>
    /// <param name="ApplyLabel">How the job is applied to, such as "Quick apply on LinkedIn"; null when the listing didn't say.</param>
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
        string? FailReason,
        string Url,
        int? Score,
        string? ApplyLabel);

    public sealed record FullScoreDetail(
        int Total,
        ScoreBreakdown Breakdown,
        IReadOnlyList<string> TopMatches,
        IReadOnlyList<string> MissingSkills,
        string Model,
        DateTimeOffset ScoredAt);

    /// <param name="FullScore">Null when the quick score stopped the job below the cutoff, or it isn't scored yet.</param>
    /// <param name="Attempts">Every try at applying, newest first (milestone 6 decision 10).</param>
    public sealed record JobDetail(JobListItem Job, int? QuickScore, FullScoreDetail? FullScore, IReadOnlyList<ApplyingEndpoints.AttemptItem> Attempts);

    private static readonly Expression<Func<JobPosting, JobListItem>> ToListItem = job => new JobListItem(
        job.Id, job.Source, job.Title, job.Company, job.Location, job.SalaryText, job.PostedAt,
        job.DiscoveredAt, job.Status, job.RejectReason, job.FailReason, job.Url, job.Score, ApplyLabel.Describe(job.Source, job.ApplyType));

    private static readonly Func<JobPosting, JobListItem> ToListItemOf = ToListItem.Compile();

    public static RouteGroupBuilder MapJobEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/jobs", List);
        api.MapGet("/jobs/{id:int}", Get);
        api.MapPost("/jobs/{id:int}/approve", Approve);
        api.MapGet("/jobs/{id:int}/resume", Resume);
        api.MapPost("/jobs/{id:int}/resume/render", RenderResume);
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
                : null,
            await ApplyingEndpoints.AttemptsAsync(db, id, cancellationToken)));
    }
    /// <summary>
    /// The dashboard's Approve (design §4): a Notified or Below threshold job becomes Approved and is queued for
    /// tailoring, as GO does on Telegram.
    /// </summary>
    private static async Task<IResult> Approve(int id, LeaveNowDbContext db, IBackgroundJobClient backgroundJobs, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.SingleOrDefaultAsync(job => job.Id == id, cancellationToken);
        if (job is null)
        {
            return Results.NotFound();
        }

        if (job.Status is not (JobStatus.Notified or JobStatus.BelowThreshold))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "This job can't be approved.",
                detail: $"Only a notified or below-threshold job can be approved; this one is {job.Status}.");
        }

        job.MoveTo(JobStatus.Approved);
        await db.SaveChangesAsync(cancellationToken);
        TailoringJobs.Enqueue(backgroundJobs, job.Id);
        return Results.Ok(ToListItemOf(job));
    }

    private static async Task<IResult> Resume(int id, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var path = await db.TailoredResumes.AsNoTracking()
            .Where(resume => resume.JobPostingId == id)
            .Select(resume => resume.PdfPath)
            .SingleOrDefaultAsync(cancellationToken);
        return path is not null && File.Exists(path)
            ? Results.File(path, "application/pdf", $"resume-{id}.pdf")
            : Results.NotFound();
    }

    /// <summary>
    /// Lays out the resume of a job still waiting to be applied to (Tailored, or Needs manual for the user to apply with)
    /// again from its stored content and the current profile, overwriting the PDF, without calling Claude. For after the
    /// template or the profile's skill groups change.
    /// </summary>
    private static async Task<IResult> RenderResume(int id, LeaveNowDbContext db, IResumeRenderer renderer, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == id, cancellationToken);
        if (job is null)
        {
            return Results.NotFound();
        }

        if (job.Status is not (JobStatus.Tailored or JobStatus.NeedsManual))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "This job's resume can't be rendered again.",
                detail: $"Only the resume of a job waiting to be applied to can be rendered again; this one is {job.Status}.");
        }

        var resume = await db.TailoredResumes.AsNoTracking().SingleOrDefaultAsync(resume => resume.JobPostingId == id, cancellationToken);
        if (resume is null)
        {
            return Results.NotFound();
        }

        var profile = (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();
        ResumeDocument document;
        try
        {
            document = TailoredResumeBuilder.Build(resume.Content, profile);
        }
        catch (TailoringException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The profile no longer matches this resume.",
                detail: ex.Message);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(resume.PdfPath)!);
        await File.WriteAllBytesAsync(resume.PdfPath, renderer.Render(document), cancellationToken);
        return Results.NoContent();
    }
}
