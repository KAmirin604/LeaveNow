using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Notifications;

public static class ApplyMessages
{
    public static QuestionMessage Question(PendingQuestion question, JobPosting job) =>
        new(question.Id, job.Id, job.Title, job.Company, question.Question, question.Options, question.Kind == FieldKind.MultiSelect);

    public static ApplyResultMessage Result(ApplicationAttempt attempt, JobPosting job) =>
        new(job.Id, job.Title, job.Company, job.Url, JobSites.All[job.Source].DisplayName, attempt.Outcome!.Value, job.Status, attempt.Error);

    /// <summary>The message for the job's latest reported attempt, or null if it has none.</summary>
    public static async Task<ApplyResultMessage?> LatestResultAsync(LeaveNowDbContext db, JobPosting job, CancellationToken cancellationToken)
    {
        var attempt = await db.ApplicationAttempts.AsNoTracking()
            .Where(a => a.JobPostingId == job.Id && ApplicationAttempt.ReportedOutcomes.Contains(a.Outcome))
            .OrderByDescending(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return attempt is null ? null : Result(attempt, job);
    }
}
