using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>JobStreet Malaysia read and applied to through LeaveNow's Chrome window; <see cref="JobStreetPages"/> and <see cref="JobStreetApplyPages"/> do the reading.</summary>
public sealed class JobStreetSite(IBrowserSession browser, TimeProvider clock) : IJobSite
{
    public JobSource Source => JobSource.JobStreet;

    public bool CanApply => true;

    public async Task<ApplyResult> ApplyAsync(
        JobPosting job, ResumeFile resume, AnswerResolver answers, bool dryRun, Func<CancellationToken, Task> beforeSubmit, CancellationToken cancellationToken) =>
        await ApplyFormRunner.RunAsync(await JobStreetApplyForm.OpenAsync(browser, job, cancellationToken), answers, resume, dryRun, beforeSubmit, cancellationToken);

    public async Task<SearchPage> SearchAsync(SavedSearch search, int pageNumber, CancellationToken cancellationToken)
    {
        var page = await browser.LoadPageAsync(JobStreetPages.SearchUrl(search, pageNumber), cancellationToken);
        return JobStreetPages.ParseSearch(page.Html, page.Url, clock.GetUtcNow());
    }

    public async Task<JobDetails> GetDetailsAsync(string url, CancellationToken cancellationToken)
    {
        var page = await browser.LoadPageAsync(SitePages.OnSite(Source, url), cancellationToken);
        return JobStreetPages.ParseDetails(page.Html, page.Url);
    }
}
