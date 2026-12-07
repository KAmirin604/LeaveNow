using Hangfire;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Sites;

namespace LeaveNow.Infrastructure.Browser;

public sealed class BrowserJobs(IBrowserSession browser)
{
    [Queue(BrowserQueue.Name)]
    [AutomaticRetry(Attempts = 0)]
    public Task OpenLoginAsync(JobSource site, CancellationToken cancellationToken) =>
        browser.OpenLoginAsync(JobSites.All[site].LoginUrl, cancellationToken);
}
