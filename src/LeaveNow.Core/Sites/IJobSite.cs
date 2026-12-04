using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Sites;

/// <summary>
/// One job site (design §3). Implementations only read pages and fill forms; the caller decides how many pages to read,
/// paces every page load and decides which job to apply to. On a CAPTCHA, login page or unexpected page they throw
/// <see cref="SiteProblemException"/>.
/// </summary>
public interface IJobSite
{
    JobSource Source { get; }

    /// <summary>Whether <see cref="ApplyAsync"/> can fill this site's forms. LinkedIn and JobStreet can't until milestone 6b.</summary>
    bool CanApply { get; }

    /// <summary>Reads one page of results for the saved search. <paramref name="pageNumber"/> starts at 1.</summary>
    Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken);

    /// <summary>Opens the listing at <paramref name="url"/> and reads it.</summary>
    Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the job's apply form and fills every step from <paramref name="answers"/>, uploading
    /// <paramref name="resumePdf"/>. Never submits a form with an unanswered required field, and stops before Submit
    /// when <paramref name="dryRun"/> is true (design §8).
    /// </summary>
    Task<ApplyResult> ApplyAsync(JobPosting job, string resumePdf, AnswerResolver answers, bool dryRun, CancellationToken cancellationToken);
}
