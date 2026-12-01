using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Browser;

public sealed class BrowserJobs(IBrowserSession browser)
{
    /// <summary>
    /// Opens the site's login page in LeaveNow's Chrome and holds the browser worker until the user closes the window
    /// (design §4 Rules: the user logs in by hand; LeaveNow never sees, stores or types the password).
    /// </summary>
    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public Task OpenLoginAsync(JobSource site, CancellationToken cancellationToken) =>
        browser.OpenLoginAsync(JobSites.All[site].LoginUrl, cancellationToken);
}
