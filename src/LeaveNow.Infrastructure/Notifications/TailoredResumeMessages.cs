using LeaveNow.Core.Jobs;
using LeaveNow.Core.Notifications;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Scoring;
using LeaveNow.Core.Tailoring;
using LeaveNow.Infrastructure.Persistence;
using LeaveNow.Infrastructure.Tailoring;
using Microsoft.EntityFrameworkCore;

namespace LeaveNow.Infrastructure.Notifications;

public static class TailoredResumeMessages
{
    /// <summary>The PDF's message for a job, with the missing skills from its full score that the profile still lacks.</summary>
    public static async Task<TailoredResumeMessage> LoadAsync(
        LeaveNowDbContext db, JobPosting job, TailoredResume resume, CancellationToken cancellationToken)
    {
        var missing = await db.JobScores.AsNoTracking()
            .Where(s => s.JobPostingId == job.Id && s.Stage == ScoreStage.Full)
            .Select(s => s.MissingSkills)
            .SingleOrDefaultAsync(cancellationToken);
        var profile = (await db.Profiles.AsNoTracking().SingleOrDefaultAsync(cancellationToken))?.Data ?? new ProfileData();
        return new TailoredResumeMessage(
            job.Id,
            job.Title,
            job.Company,
            job.Status,
            MissingSkills.StillMissing(missing ?? [], profile),
            resume.UnsupportedClaims,
            job.ApplyType == ApplyType.External,
            resume.Notes.Count);
    }
}
