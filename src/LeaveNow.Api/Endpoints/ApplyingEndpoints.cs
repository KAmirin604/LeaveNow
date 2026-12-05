using Hangfire;
using LeaveNow.Core.Applying;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Validation;
using LeaveNow.Infrastructure.Applying;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

/// <summary>Application attempts, their screenshots and the questions forms asked (milestone 6 decision 10).</summary>
public static class ApplyingEndpoints
{
    /// <param name="ScreenshotUrl">Null when the attempt has no screenshot.</param>
    public sealed record AttemptItem(
        int Id,
        DateTimeOffset StartedAt,
        DateTimeOffset? FinishedAt,
        ApplyOutcome? Outcome,
        bool DryRun,
        string? Error,
        string? ScreenshotUrl);

    public sealed record QuestionItem(int Id, int JobId, string JobTitle, string Company, string Question, FieldKind Kind, IReadOnlyList<string> Options, DateTimeOffset AskedAt);

    public sealed record AnswerRequest(string Answer);

    public sealed record AnswerResponse(int Id, string Answer);

    public static RouteGroupBuilder MapApplyingEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/attempts/{id:int}/screenshot", Screenshot);
        api.MapGet("/questions", OpenQuestions);
        api.MapPost("/questions/{id:int}/answer", Answer);
        return api;
    }

    public static string? ScreenshotUrl(ApplicationAttempt attempt) =>
        attempt.ScreenshotPath is null ? null : $"/api/attempts/{attempt.Id}/screenshot";

    public static async Task<List<AttemptItem>> AttemptsAsync(LeaveNowDbContext db, int jobId, CancellationToken cancellationToken)
    {
        var attempts = await db.ApplicationAttempts.AsNoTracking()
            .Where(a => a.JobPostingId == jobId)
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);
        return attempts.Select(a => new AttemptItem(a.Id, a.StartedAt, a.FinishedAt, a.Outcome, a.DryRun, a.Error, ScreenshotUrl(a))).ToList();
    }

    private static async Task<IResult> Screenshot(int id, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        var path = await db.ApplicationAttempts.AsNoTracking().Where(a => a.Id == id).Select(a => a.ScreenshotPath).SingleOrDefaultAsync(cancellationToken);
        return path is not null && File.Exists(path) ? Results.File(path, "image/png") : Results.NotFound();
    }

    private static async Task<IResult> OpenQuestions(LeaveNowDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await db.PendingQuestions.AsNoTracking()
            .Where(q => q.Answer == null)
            .OrderBy(q => q.Id)
            .Join(db.Jobs, q => q.JobPostingId, j => j.Id, (q, j) => new QuestionItem(q.Id, j.Id, j.Title, j.Company, q.Question, q.Kind, q.Options, q.AskedAt))
            .ToListAsync(cancellationToken));

    /// <summary>Answering in Settings works like answering on Telegram, and the answer goes into the answer bank too.</summary>
    private static async Task<IResult> Answer(
        int id, AnswerRequest request, LeaveNowDbContext db, IBackgroundJobClient jobs, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (await db.PendingQuestions.SingleOrDefaultAsync(q => q.Id == id, cancellationToken) is not { } question)
        {
            return Results.NotFound();
        }

        if (!question.IsOpen)
        {
            return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "This question is already answered.", detail: $"Answer: {question.Answer}");
        }

        if (await QuestionAnswers.AnswerAsync(db, question, request.Answer ?? "", AnswerSource.Settings, clock.GetUtcNow(), cancellationToken) is not { } answer)
        {
            return Results.ValidationProblem(new ValidationErrors
            {
                {
                    "answer",
                    question.Kind == FieldKind.MultiSelect ? $"Pick one or more of: {string.Join(", ", question.Options)}."
                    : question.IsChoice ? $"Pick one of: {string.Join(", ", question.Options)}."
                    : question.Kind == FieldKind.Number ? "Enter a number."
                    : "Enter the answer."
                },
            });
        }

        ApplyJobs.Enqueue(jobs);
        return Results.Ok(new AnswerResponse(question.Id, answer));
    }
}
