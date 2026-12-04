using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Screening;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Tests.Persistence;

public sealed class ApplyingPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task An_attempt_a_question_and_a_failed_jobs_retry_step_round_trip()
    {
        await using (var db = _db.Create())
        {
            var job = new JobPosting { ExternalId = "li-1", Title = "Backend Developer", Company = "Acme", Url = "https://jobs.example/1" };
            job.ApplyScreening(ScreeningResult.Pass);
            job.ApplyScoring(new ScoringDecision(JobStatus.BelowThreshold, 60));
            job.MoveTo(JobStatus.Approved);
            job.MoveTo(JobStatus.Tailored);
            job.MoveTo(JobStatus.Applying);
            job.Fail("Submit button missing");
            db.Jobs.Add(job);
            await db.SaveChangesAsync();

            var attempt = ApplicationAttempt.Start(job.Id, dryRun: true, Now);
            attempt.Finish(ApplyOutcome.NeedsAnswer, Now.AddMinutes(1), "Needs an answer", Now.AddMinutes(6));
            attempt.ScreenshotPath = @"C:\data\screenshots\1-1.png";
            db.ApplicationAttempts.Add(attempt);

            var field = new FormField { Id = "source", Label = "How did you hear about us?", Kind = FieldKind.Select, Required = true, Options = ["LinkedIn", "A friend"] };
            var question = PendingQuestion.Ask(job.Id, field, Now);
            question.TelegramMessageId = 321;
            db.PendingQuestions.Add(question);
            await db.SaveChangesAsync();
        }

        await using var fresh = _db.Create();
        var savedJob = await fresh.Jobs.SingleAsync();
        var saved = await fresh.ApplicationAttempts.SingleAsync();
        var asked = await fresh.PendingQuestions.SingleAsync();

        Assert.Equal((JobStatus.Failed, JobStatus.Tailored), (savedJob.Status, savedJob.RetryTo));
        Assert.Equal((ApplyOutcome.NeedsAnswer, true, Now.AddMinutes(6)), (saved.Outcome, saved.DryRun, saved.NextApplyAt));
        Assert.Equal(@"C:\data\screenshots\1-1.png", saved.ScreenshotPath);
        Assert.Null(saved.NotifiedAt);
        Assert.Equal(("How did you hear about us?", FieldKind.Select, 321), (asked.Question, asked.Kind, asked.TelegramMessageId));
        Assert.Equal(["LinkedIn", "A friend"], asked.Options);
        Assert.True(asked.IsOpen);

        Assert.Equal("A friend", asked.Accept("a friend", Now));
        await fresh.SaveChangesAsync();

        await using var again = _db.Create();
        Assert.Equal("A friend", (await again.PendingQuestions.SingleAsync()).Answer);
    }
}
