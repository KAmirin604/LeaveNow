using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>LinkedIn read through LeaveNow's Chrome window; <see cref="LinkedInPages"/> does the reading.</summary>
public sealed class LinkedInSite(IBrowserSession browser, TimeProvider clock) : IJobSite
{
    public JobSource Source => JobSource.LinkedIn;

    public bool CanApply => false;

    public Task<ApplyResult> ApplyAsync(JobPosting job, string resumePdf, AnswerResolver answers, bool dryRun, CancellationToken cancellationToken) =>
        throw new NotSupportedException("LinkedIn's Easy Apply form filler comes in milestone 6b.");

    public async Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken)
    {
        var page = await browser.LoadPageAsync(LinkedInPages.SearchUrl(search, pageNumber), cancellationToken);
        return LinkedInPages.ParseSearch(page.Html, page.Url, clock.GetUtcNow());
    }

    public async Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken)
    {
        var page = await browser.LoadPageAsync(SitePages.OnSite(Source, url), cancellationToken);
        return LinkedInPages.ParseDetails(page.Html, page.Url);
    }
}
