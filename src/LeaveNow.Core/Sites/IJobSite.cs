using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;

namespace LeaveNow.Core.Sites;

/// <summary>
/// One job site (design §3). Implementations only read pages; the caller decides how many pages to read and paces
/// every page load. On a CAPTCHA, login page or unexpected page they throw <see cref="SiteProblemException"/>.
/// Applying (<c>ApplyAsync</c>) is added in milestone 6 with the types it needs.
/// </summary>
public interface IJobSite
{
    JobSource Source { get; }

    /// <summary>Reads one page of results for the saved search. <paramref name="pageNumber"/> starts at 1.</summary>
    Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken);

    /// <summary>Opens the listing at <paramref name="url"/> and reads it.</summary>
    Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken);
}
