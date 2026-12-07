using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Scoring;
using LeaveNow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Notifications;

public static class JobAlerts
{
    public static async Task<Dictionary<int, JobAlert>> LoadAsync(LeaveNowDbContext db, IReadOnlyCollection<JobPosting> jobs, CancellationToken cancellationToken)
    {
        var ids = jobs.Select(job => job.Id).ToList();
        var fullScores = await db.JobScores.AsNoTracking()
            .Where(score => ids.Contains(score.JobPostingId) && score.Stage == ScoreStage.Full)
            .ToDictionaryAsync(score => score.JobPostingId, cancellationToken);
        return jobs.ToDictionary(job => job.Id, job =>
        {
            var full = fullScores.GetValueOrDefault(job.Id);
            return new JobAlert(
                job.Id, job.Title, job.Company, job.Location, job.SalaryText, job.Url, job.Score ?? 0,
                full?.Breakdown, full?.TopMatches ?? [], full?.MissingSkills ?? [], job.Source, job.ApplyType);
        });
    }
}
