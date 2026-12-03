using LeaveNow.Core.Jobs;
using LeaveNow.Core.Profiles;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Scoring;

public interface IJobScorer
{
    Task<QuickScore> QuickScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken);

    Task<FullScore> FullScoreAsync(JobPosting job, ProfileData profile, JobPreferences preferences, CancellationToken cancellationToken);
}
