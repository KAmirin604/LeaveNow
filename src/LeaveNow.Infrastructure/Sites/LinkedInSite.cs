using LeaveNow.Core.Applying;
using LeaveNow.Core.Jobs;
using LeaveNow.Core.Settings;
using LeaveNow.Core.Sites;
using LeaveNow.Infrastructure.Browser;

namespace LeaveNow.Infrastructure.Sites;

/// <summary>LinkedIn read and applied to through LeaveNow's Chrome window; <see cref="LinkedInPages"/> and <see cref="LinkedInApplyPages"/> do the reading.</summary>
public sealed class LinkedInSite(IBrowserSession browser, TimeProvider clock) : IJobSite
{
    public JobSource Source => JobSource.LinkedIn;

    public bool CanApply => true;

    public async Task<ApplyResult> ApplyAsync(
        JobPosting job, ResumeFile resume, AnswerResolver answers, bool dryRun, Func<CancellationToken, Task> beforeSubmit, CancellationToken cancellationToken) =>
        await LinkedInApplyForm.OpenAsync(browser, job, cancellationToken) is { } form
            ? await ApplyFormRunner.RunAsync(form, answers, resume, dryRun, beforeSubmit, cancellationToken)
            : new ApplyResult.OffSite();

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
