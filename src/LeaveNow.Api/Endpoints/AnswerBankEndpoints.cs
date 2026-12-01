using LeaveNow.Core.Settings;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Api.Endpoints;

public static class AnswerBankEndpoints
{
    public sealed record AnswerRequest(string Question, string Answer);

    public static RouteGroupBuilder MapAnswerBankEndpoints(this RouteGroupBuilder api)
    {
        var answers = api.MapGroup("/answers");
        answers.MapGet("", List);
        answers.MapPost("", Create);
        answers.MapPut("/{id:int}", Update);
        answers.MapDelete("/{id:int}", Delete);
        return api;
    }

    private static async Task<IResult> List(LeaveNowDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await db.AnswerBank.AsNoTracking().OrderBy(a => a.Question).ToListAsync(cancellationToken));

    private static async Task<IResult> Create(AnswerRequest request, LeaveNowDbContext db, TimeProvider clock, CancellationToken cancellationToken)
    {
        var errors = AnswerBankEntry.Validate(request.Question, request.Answer);
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        var entry = new AnswerBankEntry { Answer = request.Answer.Trim(), Source = AnswerSource.Settings, CreatedAt = clock.GetUtcNow() };
        entry.SetQuestion(request.Question);
        if (await IsDuplicateAsync(db, entry.NormalizedQuestion, exceptId: null, cancellationToken))
        {
            return Duplicate();
        }

        db.AnswerBank.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        return Results.Created($"/api/answers/{entry.Id}", entry);
    }

    private static async Task<IResult> Update(int id, AnswerRequest request, LeaveNowDbContext db, CancellationToken cancellationToken)
    {
        if (await db.AnswerBank.FindAsync([id], cancellationToken) is not { } entry)
        {
            return Results.NotFound();
        }

        var errors = AnswerBankEntry.Validate(request.Question, request.Answer);
        if (!errors.IsValid)
        {
            return Results.ValidationProblem(errors);
        }

        entry.SetQuestion(request.Question);
        entry.Answer = request.Answer.Trim();
        if (await IsDuplicateAsync(db, entry.NormalizedQuestion, exceptId: id, cancellationToken))
        {
            return Duplicate();
        }

        await db.SaveChangesAsync(cancellationToken);
        return Results.Ok(entry);
    }

    private static async Task<IResult> Delete(int id, LeaveNowDbContext db, CancellationToken cancellationToken) =>
        await db.AnswerBank.Where(a => a.Id == id).ExecuteDeleteAsync(cancellationToken) == 0
            ? Results.NotFound()
            : Results.NoContent();

    private static Task<bool> IsDuplicateAsync(LeaveNowDbContext db, string normalizedQuestion, int? exceptId, CancellationToken cancellationToken) =>
        db.AnswerBank.AnyAsync(a => a.NormalizedQuestion == normalizedQuestion && a.Id != exceptId, cancellationToken);

    private static IResult Duplicate() =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "You already have an answer for this question.");
}
